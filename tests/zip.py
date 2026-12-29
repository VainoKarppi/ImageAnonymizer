"""Run with python tests/zip.py and Node.js 18+ to check browser ZIP interoperability."""
import io
import pathlib
import subprocess
import zipfile

root = pathlib.Path(__file__).resolve().parents[1]
script = (root / 'src/web/zip.js').read_text(encoding='utf-8')
script += r"""
const entries = [1, 3].map(index => ({
  name: index + '-v\u00e4in\u00f6-blurred.png',
  blob: new Blob([Uint8Array.of(0, 255, index)])
}));
createZip(entries).then(async blob => {
  process.stdout.write(Buffer.from(await blob.arrayBuffer()));
});
"""
data = subprocess.check_output(['node', '-'], input=script.encode())
with zipfile.ZipFile(io.BytesIO(data)) as archive:
    assert archive.testzip() is None
    assert archive.namelist() == ['1-väinö-blurred.png', '3-väinö-blurred.png']
    for index, name in zip((1, 3), archive.namelist()):
        assert archive.read(name) == bytes([0, 255, index])
print('ZIP interoperability passed')
