'use strict';

// PNGs are already compressed. Store their blobs directly and read one at a
// time for CRC-32 so assembling the archive needs no second full batch in RAM.
async function createZip(entries) {
  const table = Uint32Array.from({ length: 256 }, (_, value) => {
    for (let i = 0; i < 8; i++) {
      value = (value >>> 1) ^ ((value & 1) ? 0xedb88320 : 0);
    }
    return value;
  });
  const encoder = new TextEncoder();
  const files = [];
  const directory = [];
  let offset = 0;
  let directorySize = 0;

  for (const { name, blob } of entries) {
    const filename = encoder.encode(name);
    directorySize += 46 + filename.length;
    if (entries.length >= 65535 || offset + 30 + filename.length + blob.size + directorySize + 22 >= 2 ** 32) {
      throw new Error('ZIP limit reached. Download smaller batches or individual PNGs.');
    }

    let crc = 0xffffffff;
    for (const byte of new Uint8Array(await blob.arrayBuffer())) {
      crc = table[(crc ^ byte) & 255] ^ (crc >>> 8);
    }

    // The local header and central directory share the same 26-byte fields.
    const header = new DataView(new ArrayBuffer(30));
    header.setUint32(0, 0x04034b50, true);
    header.setUint16(4, 20, true);
    header.setUint16(6, 0x0800, true); // UTF-8
    header.setUint16(12, 0x21, true); // 1980-01-01
    header.setUint32(14, ~crc, true);
    header.setUint32(18, blob.size, true);
    header.setUint32(22, blob.size, true);
    header.setUint16(26, filename.length, true);
    files.push(header, filename, blob);

    const record = new DataView(new ArrayBuffer(46));
    record.setUint32(0, 0x02014b50, true);
    record.setUint16(4, 20, true);
    new Uint8Array(record.buffer, 6).set(new Uint8Array(header.buffer, 4));
    record.setUint32(42, offset, true);
    directory.push(record, filename);
    offset += 30 + filename.length + blob.size;
  }

  const end = new DataView(new ArrayBuffer(22));
  end.setUint32(0, 0x06054b50, true);
  end.setUint16(8, entries.length, true);
  end.setUint16(10, entries.length, true);
  end.setUint32(12, directorySize, true);
  end.setUint32(16, offset, true);
  return new Blob([...files, ...directory, end], { type: 'application/zip' });
}
