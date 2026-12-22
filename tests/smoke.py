"""Real model inference smoke tests; synthetic image, not an accuracy benchmark."""
import json, os, pathlib, socket, struct, subprocess, sys, tempfile, time, urllib.request, urllib.error, zlib, shutil

def png(w,h):
    def chunk(t,d): return struct.pack('!I',len(d))+t+d+struct.pack('!I',zlib.crc32(t+d)&0xffffffff)
    return b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!IIBBBBB',w,h,8,2,0,0,0))+chunk(b'IDAT',zlib.compress((b'\0'+b'\x80\x80\x80'*w)*h))+chunk(b'IEND',b'')

with tempfile.TemporaryDirectory() as temp:
    root=pathlib.Path(temp)/'app'; shutil.copytree(sys.argv[1],root)
    exe=root/('ImageAnonymizer.exe' if os.name=='nt' else 'ImageAnonymizer')
    if os.name!='nt': exe.chmod(0o755)
    # First start must generate settings using --skip. Use a private ephemeral port on restart.
    log=open(pathlib.Path(temp)/'server.log','w+')
    proc=subprocess.Popen([str(exe),'--skip'],cwd=root,stdout=log,stderr=subprocess.STDOUT)
    try:
        deadline=time.monotonic()+30
        while not (root/'settings.json').exists():
            if proc.poll() is not None or time.monotonic()>deadline: raise RuntimeError('Settings creation failed')
            time.sleep(.2)
        time.sleep(.3)
        proc.terminate(); proc.wait(timeout=20)
        settings=json.loads((root/'settings.json').read_text()); assert settings['MaxResolution']==1440 and settings['Faces'] and settings['Plates']
        with socket.socket() as sock: sock.bind(('127.0.0.1',0)); port=sock.getsockname()[1]
        settings['Port']=port; (root/'settings.json').write_text(json.dumps(settings))
        proc=subprocess.Popen([str(exe),'--skip'],cwd=root,stdout=log,stderr=subprocess.STDOUT)
        base=f'http://127.0.0.1:{port}'
        deadline=time.monotonic()+360
        while True:
            if proc.poll() is not None or time.monotonic()>deadline: raise RuntimeError('Startup failed')
            try:
                with urllib.request.urlopen(base+'/health',timeout=2) as r: assert json.load(r)['status']=='ok'; break
            except OSError: time.sleep(1)
        for path in ('/','/docs','/config','/openapi.json','/swagger/index.html'):
            with urllib.request.urlopen(base+path,timeout=15) as r: assert r.status==200
        image=png(1920,1080); boundary='smoketest-boundary'
        body=(f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="test.png"\r\nContent-Type: image/png\r\n\r\n'.encode()+image+f'\r\n--{boundary}--\r\n'.encode())
        def request(query): return urllib.request.urlopen(urllib.request.Request(base+'/blur?'+query,body,{'Content-Type':f'multipart/form-data; boundary={boundary}'}),timeout=180)
        for query in ('faces=true&plates=false','faces=false&plates=true','faces=true&plates=true'):
            with request(query+'&max_resolution=720&mode=solid') as r:
                data=r.read(); assert data[:8]==b'\x89PNG\r\n\x1a\n'; assert struct.unpack('!II',data[16:24])==(1280,720); assert r.headers['X-Faces-Detected']=='0' and r.headers['X-Plates-Detected']=='0'
        try: request('faces=false&plates=false'); raise AssertionError('Expected rejection')
        except urllib.error.HTTPError as e: assert e.code==422
        print('Integration smoke tests passed')
    finally:
        if proc.poll() is None: proc.terminate(); proc.wait(timeout=20)
        log.seek(0); print(log.read()); log.close()
