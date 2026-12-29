"""Shared helpers for integration tests: start a published app on an ephemeral port."""
import contextlib, json, os, pathlib, shutil, socket, ssl, struct, subprocess, tempfile, time, urllib.request, zlib


def png(width, height):
    def chunk(tag, data):
        return struct.pack('!I', len(data)) + tag + data + struct.pack('!I', zlib.crc32(tag + data) & 0xffffffff)

    return (b'\x89PNG\r\n\x1a\n'
            + chunk(b'IHDR', struct.pack('!IIBBBBB', width, height, 8, 2, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress((b'\0' + b'\x80\x80\x80' * width) * height))
            + chunk(b'IEND', b''))


def post_image(base, image_bytes, filename, query, content_type='image/png', context=None):
    return post_multipart(base + '/blur?' + query,
                          [('file', image_bytes, filename, content_type)], context=context)


def post_multipart(url, files, context=None):
    """files is a list of (field_name, bytes, filename, content_type)."""
    boundary = 'test-boundary'
    body = b''
    for name, data, filename, content_type in files:
        body += (f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"; filename="{filename}"\r\n'
                 f'Content-Type: {content_type}\r\n\r\n').encode()
        body += data + b'\r\n'
    body += f'--{boundary}--\r\n'.encode()
    request = urllib.request.Request(
        url,
        body,
        {'Content-Type': f'multipart/form-data; boundary={boundary}'})
    return urllib.request.urlopen(request, timeout=300, context=context)


class Server:
    def __init__(self, base, restart):
        self.base = base
        self._restart = restart

    def restart(self, https=False):
        self.base = self._restart(https)
        return self.base


@contextlib.contextmanager
def server(app_dir):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp) / 'app'
        shutil.copytree(app_dir, root)
        exe = root / ('ImageAnonymizer.exe' if os.name == 'nt' else 'ImageAnonymizer')
        if os.name != 'nt':
            exe.chmod(0o755)
        log = open(pathlib.Path(temp) / 'server.log', 'w+')
        proc = None
        try:
            # Exercise unattended setup independently of any existing deployment settings.
            (root / 'settings.json').unlink(missing_ok=True)
            (root / 'settings-local.json').unlink(missing_ok=True)
            invalid = subprocess.run([str(exe), '--unknown'], cwd=root, stdin=subprocess.DEVNULL,
                                     capture_output=True, timeout=30)
            assert invalid.returncode == 2 and b'--server' in invalid.stderr
            help_result = subprocess.run([str(exe), '--help'], cwd=root, stdin=subprocess.DEVNULL,
                                         capture_output=True, timeout=30)
            assert help_result.returncode == 0 and b'--port' in help_result.stdout and b'--verbose' in help_result.stdout
            bad_port = subprocess.run([str(exe), '--port', '99999'], cwd=root, stdin=subprocess.DEVNULL,
                                      capture_output=True, timeout=30)
            assert bad_port.returncode == 2 and b'Invalid value for --port' in bad_port.stderr
            assert not (root / 'settings.json').exists()
            proc = subprocess.Popen([str(exe), '--server'], cwd=root, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
            deadline = time.monotonic() + 30
            while not (root / 'settings.json').exists():
                if proc.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Settings creation failed')
                time.sleep(.2)
            time.sleep(.3)
            proc.terminate()
            proc.wait(timeout=20)
            proc = None
            settings = json.loads((root / 'settings.json').read_text())
            assert settings['MaxResolution'] == 1440 and settings['Faces'] and settings['Plates']
            assert not settings.get('Https', False)
            assert settings['DefaultLanguage'] == 'en'
            assert not (root / 'settings-local.json').exists()

            def launch(https):
                nonlocal proc
                if proc is not None and proc.poll() is None:
                    proc.terminate()
                    proc.wait(timeout=20)
                settings = json.loads((root / 'settings.json').read_text())
                with socket.socket() as sock:
                    sock.bind(('127.0.0.1', 0))
                    settings['Port'] = sock.getsockname()[1]
                settings['Https'] = https
                if https:
                    settings['DefaultLanguage'] = 'automatic'
                    settings['AutoProcess'] = False
                    settings['AutoDownload'] = True
                if https:
                    cert = pathlib.Path(temp) / 'test-cert.pfx'
                    # Allow an ephemeral test PFX on machines with a read-only certificate store.
                    if os.environ.get('IMAGEANONYMIZER_TEST_PFX'):
                        shutil.copyfile(os.environ['IMAGEANONYMIZER_TEST_PFX'], cert)
                    if not cert.exists():
                        subprocess.run(
                            ['dotnet', 'dev-certs', 'https', '--export-path', str(cert), '--password', 'test'],
                            check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                    settings['CertificatePath'] = str(cert)
                    settings['CertificatePassword'] = 'test'
                    context = ssl._create_unverified_context()
                else:
                    settings.pop('CertificatePath', None)
                    settings.pop('CertificatePassword', None)
                    context = None
                (root / 'settings.json').write_text(json.dumps(settings))
                proc = subprocess.Popen([str(exe), '--server'], cwd=root, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
                base = f'{"https" if https else "http"}://127.0.0.1:{settings["Port"]}'
                deadline = time.monotonic() + 360
                while True:
                    if proc.poll() is not None or time.monotonic() > deadline:
                        raise RuntimeError('Startup failed')
                    try:
                        with urllib.request.urlopen(base + '/health', timeout=2, context=context) as response:
                            if json.load(response)['status'] == 'ok':
                                return base
                    except OSError:
                        time.sleep(1)

            base = launch(False)
            # Server mode must fail instead of silently publishing on a different port.
            conflict = subprocess.run([str(exe), '--server'], cwd=root, stdin=subprocess.DEVNULL,
                                      capture_output=True, timeout=60)
            assert conflict.returncode == 1 and b'address already in use' in conflict.stderr.lower(), conflict.stderr
            yield Server(base, launch)
        finally:
            if proc is not None and proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=20)
            log.seek(0)
            print(log.read())
            log.close()
