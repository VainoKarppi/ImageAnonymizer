"""Positive detection tests using the bundled example images."""
import pathlib, sys, urllib.request
from harness import post_image, server

# (minimum faces, minimum plates)
EXPECTED = {
    'example-faces-and-plates-crosswalk.png': (1, 1),
    'example-faces-and-plates-winter-road.png': (0, 1),
    'example-faces-crowd.png': (1, 0),
    'example-plates-city-traffic.png': (0, 1),
    'example-plates-multi-lane-traffic.png': (0, 1),
}

with server(sys.argv[1]) as s:
    base = s.base
    examples = pathlib.Path(__file__).resolve().parent.parent / 'examples'
    for name, (min_faces, min_plates) in EXPECTED.items():
        path = examples / name
        assert path.exists(), f'Missing example image: {path}'
        with post_image(base, path.read_bytes(), path.name,
                        'faces=true&plates=true&max_resolution=0&mode=solid') as response:
            data = response.read()
            assert data[:8] == b'\x89PNG\r\n\x1a\n'
            faces = int(response.headers['X-Faces-Detected'])
            plates = int(response.headers['X-Plates-Detected'])
        print(f'{name}: faces={faces}, plates={plates}')
        assert faces >= min_faces, f'{name}: expected >= {min_faces} faces, got {faces}'
        assert plates >= min_plates, f'{name}: expected >= {min_plates} plates, got {plates}'
    print('Example image tests passed')
