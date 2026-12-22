"""Shared helpers for integration tests: start a published app on an ephemeral port."""
import contextlib, json, os, pathlib, shutil, socket, struct, subprocess, tempfile, time, urllib.request, zlib


def png(width, height):
    def chunk(tag, data):
        return struct.pack('!I', len(data)) + tag + data + struct.pack('!I', zlib.crc32(tag + data) & 0xffffffff)

    return (b'\x89PNG\r\n\x1a\n'
            + chunk(b'IHDR', struct.pack('!IIBBBBB', width, height, 8, 2, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress((b'\0' + b'\x80\x80\x80' * width) * height))
            + chunk(b'IEND', b''))


def post_image(base, image_bytes, filename, query, content_type='image/png'):
    boundary = 'test-boundary'
    body = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{filename}"\r\n'
            f'Content-Type: {content_type}\r\n\r\n'.encode()
            + image_bytes
            + f'\r\n--{boundary}--\r\n'.encode())
    request = urllib.request.Request(
        base + '/blur?' + query,
        body,
        {'Content-Type': f'multipart/form-data; boundary={boundary}'})
    return urllib.request.urlopen(request, timeout=300)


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
            # First start must generate settings using --skip. Use a private ephemeral port on restart.
            proc = subprocess.Popen([str(exe), '--skip'], cwd=root, stdout=log, stderr=subprocess.STDOUT)
            deadline = time.monotonic() + 30
            while not (root / 'settings.json').exists():
                if proc.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Settings creation failed')
                time.sleep(.2)
            time.sleep(.3)
            proc.terminate()
            proc.wait(timeout=20)
            settings = json.loads((root / 'settings.json').read_text())
            assert settings['MaxResolution'] == 1440 and settings['Faces'] and settings['Plates']
            with socket.socket() as sock:
                sock.bind(('127.0.0.1', 0))
                port = sock.getsockname()[1]
            settings['Port'] = port
            (root / 'settings.json').write_text(json.dumps(settings))
            proc = subprocess.Popen([str(exe), '--skip'], cwd=root, stdout=log, stderr=subprocess.STDOUT)
            base = f'http://127.0.0.1:{port}'
            deadline = time.monotonic() + 360
            while True:
                if proc.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Startup failed')
                try:
                    with urllib.request.urlopen(base + '/health', timeout=2) as response:
                        if json.load(response)['status'] == 'ok':
                            break
                except OSError:
                    time.sleep(1)
            yield base
        finally:
            if proc is not None and proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=20)
            log.seek(0)
            print(log.read())
            log.close()
