"""CLI batch conversion tests using a published app folder."""
import os, pathlib, shutil, struct, subprocess, sys, tempfile
from harness import png

with tempfile.TemporaryDirectory() as temp:
    root = pathlib.Path(temp) / 'app'
    shutil.copytree(sys.argv[1], root)
    exe = root / ('ImageAnonymizer.exe' if os.name == 'nt' else 'ImageAnonymizer')
    if os.name != 'nt':
        exe.chmod(0o755)

    inputs = pathlib.Path(temp) / 'input'
    inputs.mkdir()
    (inputs / 'a.png').write_bytes(png(320, 180))
    (inputs / 'b.png').write_bytes(png(160, 120))

    def run(*args):
        return subprocess.run([str(exe), *args], cwd=root, stdin=subprocess.DEVNULL,
                              capture_output=True, timeout=300)

    missing_output = run('--input', str(inputs / 'a.png'))
    assert missing_output.returncode == 2 and b'--input requires --output' in missing_output.stderr

    single = pathlib.Path(temp) / 'single.png'
    result = run('--input', str(inputs / 'a.png'), '--output', str(single), '--faces', 'true',
                 '--plates', 'false', '--max-resolution', '120', '--mode', 'solid', '--log-file')
    assert result.returncode == 0, result.stderr
    data = single.read_bytes()
    assert data[:8] == b'\x89PNG\r\n\x1a\n'
    width, height = struct.unpack('!II', data[16:24])
    assert width == 213 and height == 120
    log = root / 'ImageAnonymizer.log'
    assert log.exists() and 'Wrote' in log.read_text(encoding='utf-8'), log.read_text(encoding='utf-8') if log.exists() else 'missing log'

    output_dir = pathlib.Path(temp) / 'masked'
    result = run('--input', str(inputs), '--output', str(output_dir), '--faces', 'true',
                 '--plates', 'false', '--max-resolution', '0')
    assert result.returncode == 0, result.stderr
    assert b'[1/2]' in result.stdout and b'[2/2]' in result.stdout, result.stdout
    assert sorted(path.name for path in output_dir.iterdir()) == ['a-blurred.png', 'b-blurred.png']
    for path in output_dir.iterdir():
        assert path.read_bytes()[:8] == b'\x89PNG\r\n\x1a\n'

    missing = run('--input', str(pathlib.Path(temp) / 'missing.png'), '--output', str(pathlib.Path(temp) / 'out.png'))
    assert missing.returncode == 1

    print('CLI batch conversion tests passed')
