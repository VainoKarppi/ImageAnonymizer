"""Real model inference smoke tests; synthetic image, not an accuracy benchmark."""
import ssl, struct, sys, urllib.error, urllib.request
from harness import png, post_image, server

with server(sys.argv[1]) as s:
    base = s.base
    for path in ('/', '/docs', '/workspace.css', '/workspace.js', '/zip.js', '/docs.css', '/docs.js', '/config', '/openapi.json', '/swagger/index.html'):
        with urllib.request.urlopen(base + path, timeout=15) as response:
            assert response.status == 200
    image = png(1920, 1080)
    for query in ('faces=true&plates=false', 'faces=false&plates=true', 'faces=true&plates=true'):
        with post_image(base, image, 'test.png', query + '&max_resolution=720&mode=solid') as response:
            data = response.read()
            assert data[:8] == b'\x89PNG\r\n\x1a\n'
            assert struct.unpack('!II', data[16:24]) == (1280, 720)
            assert int(response.headers['X-Faces-Detected']) >= 0
            assert int(response.headers['X-Plates-Detected']) >= 0
            assert response.headers['X-Output-Width'] == '1280'
            assert response.headers['X-Output-Height'] == '720'
    try:
        post_image(base, image, 'test.png', 'faces=false&plates=false')
        raise AssertionError('Expected rejection')
    except urllib.error.HTTPError as error:
        assert error.code == 422

    base = s.restart(https=True)
    context = ssl._create_unverified_context()
    with urllib.request.urlopen(base + '/health', timeout=15, context=context) as response:
        assert response.status == 200
    with post_image(base, image, 'test.png', 'faces=true&plates=false&max_resolution=720&mode=solid',
                    context=context) as response:
        assert response.read()[:8] == b'\x89PNG\r\n\x1a\n'
    print('Integration smoke tests passed')
