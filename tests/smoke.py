"""Real model inference smoke tests; synthetic image, not an accuracy benchmark."""
import json, re, ssl, struct, sys, time, urllib.error, urllib.request
from harness import bmp, pdf, png, post_image, post_multipart, server, tiff

with server(sys.argv[1]) as s:
    base = s.base
    for path in ('/', '/docs', '/workspace.css', '/workspace.js', '/languages.js', '/localizations/languages.json', '/localizations/en.json', '/zip.js', '/docs.css', '/docs.js', '/config'):
        with urllib.request.urlopen(base + path, timeout=15) as response:
            assert response.status == 200
    with urllib.request.urlopen(base + '/localizations/languages.json') as response:
        languages = json.load(response)
    bundled = ('en', 'fi', 'de', 'fr', 'sv', 'es')
    assert set(bundled).issubset(languages), languages
    with urllib.request.urlopen(base + '/docs') as response:
        docs = response.read().decode('utf-8')
    labels = set(re.findall(r'data-(?:text|label|rich)="([^"]+)"', docs))
    for code in bundled:
        with urllib.request.urlopen(base + f'/localizations/{code}.json') as response:
            messages = json.load(response)['messages']
        if code == 'en':
            reference = messages
            assert labels <= reference.keys(), labels - reference.keys()
        assert messages.keys() == reference.keys(), (code, messages.keys() ^ reference.keys())
        for key, value in messages.items():
            assert value.strip(), (code, key)
            assert sorted(re.findall(r'\{\d+\}', value)) == sorted(re.findall(r'\{\d+\}', reference[key])), (code, key)
    with urllib.request.urlopen(base + '/config') as response:
        config = json.load(response)
        assert config['default_language'] == 'en'
        assert config['auto_process'] is True and config['auto_download'] is False
        assert config['max_parallel_jobs'] >= 1
        assert config['can_save_defaults'] is False
    try:
        request = urllib.request.Request(base + '/settings/defaults', b'{}', {'Content-Type': 'application/json'})
        urllib.request.urlopen(request, timeout=15)
        raise AssertionError('Expected /settings/defaults to be unavailable in server mode')
    except urllib.error.HTTPError as error:
        assert error.code == 404
    with urllib.request.urlopen(base + '/licenses') as response:
        notices = json.load(response)
        assert 'MIT License' in notices['LICENSE']
        assert 'Apache-2.0.txt' in notices
        assert any('Microsoft.ML.OnnxRuntime/' in key and 'Microsoft Corporation' in text
                   for key, text in notices.items())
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
    for name, data in (('test.bmp', bmp(64, 48)), ('test.tiff', tiff(64, 48)), ('test.pdf', pdf(64, 48))):
        with post_image(base, data, name, 'faces=true&plates=false&max_resolution=0&mode=solid',
                        content_type='application/octet-stream') as response:
            output = response.read()
            assert output[:8] == b'\x89PNG\r\n\x1a\n', name
            assert struct.unpack('!II', output[16:24]) == (64, 48), name
            assert response.headers['X-Output-Width'] == '64'
    with post_image(base, image, 'test.png', 'faces=true&plates=false&output_format=webp') as response:
        assert response.headers.get_content_type() == 'image/png'
        assert response.read()[:8] == b'\x89PNG\r\n\x1a\n'

    try:
        post_image(base, image, 'test.png', 'faces=false&plates=false')
        raise AssertionError('Expected rejection')
    except urllib.error.HTTPError as error:
        assert error.code == 422
        assert json.load(error)['detail'] == 'Invalid detection options'

    with post_multipart(
            base + '/jobs?faces=true&plates=false&max_resolution=720&mode=solid',
            [('file', image, 'one.png', 'image/png'), ('file', image, 'two.png', 'image/png')]) as response:
        assert response.status == 202
        accepted = json.load(response)
        assert accepted['status'] == 'queued' and accepted['total'] == 2
        assert accepted['status_url'] == '/jobs/' + accepted['id']
        assert response.headers['Location'] == accepted['status_url']
    job_id = accepted['id']
    deadline = time.monotonic() + 120
    while True:
        with urllib.request.urlopen(base + '/jobs/' + job_id, timeout=30) as response:
            job = json.load(response)
        if job['status'] in ('completed', 'partial', 'failed'):
            break
        assert time.monotonic() < deadline, 'Job did not finish in time'
        time.sleep(.25)
    assert job['status'] == 'completed' and job['completed'] == 2 and job['failed'] == 0, job
    assert [item['name'] for item in job['items']] == ['one.png', 'two.png']
    for item in job['items']:
        assert item['status'] == 'completed' and item['result_url']
        with urllib.request.urlopen(base + item['result_url'], timeout=30) as response:
            data = response.read()
        assert data[:8] == b'\x89PNG\r\n\x1a\n'
        assert response.headers['X-Output-Width'] == '1280'
        assert response.headers['X-Output-Height'] == '720'

    try:
        post_multipart(base + '/jobs?faces=false&plates=false',
                       [('file', image, 'x.png', 'image/png')])
        raise AssertionError('Expected rejection')
    except urllib.error.HTTPError as error:
        assert error.code == 422
        assert json.load(error)['detail'] == 'Invalid detection options'

    for url, status, detail in (
            (base + '/jobs/missing', 404, 'Job not found'),
            (base + '/jobs/' + job_id + '/items/99/result', 404, 'Job item not found')):
        try:
            urllib.request.urlopen(url, timeout=30)
            raise AssertionError('Expected HTTP ' + str(status) + ' for ' + url)
        except urllib.error.HTTPError as error:
            assert error.code == status, (url, error.code)
            assert json.load(error)['detail'] == detail

    base = s.restart(https=True)
    context = ssl._create_unverified_context()
    with urllib.request.urlopen(base + '/config', context=context) as response:
        config = json.load(response)
        assert config['default_language'] == 'automatic'
        assert config['auto_process'] is False and config['auto_download'] is True
    with urllib.request.urlopen(base + '/health', timeout=15, context=context) as response:
        assert response.status == 200
    with post_image(base, image, 'test.png', 'faces=true&plates=false&max_resolution=720&mode=solid',
                    context=context) as response:
        assert response.read()[:8] == b'\x89PNG\r\n\x1a\n'
    print('Integration smoke tests passed')
