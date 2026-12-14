"""Refresh local App Store icons from the public catalog. No phone or account data."""
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import sys
import time
from urllib.request import urlopen
from PIL import Image

web = Path(__file__).resolve().parents[1] / 'Web'
icons = web / 'covers'
icons.mkdir(exist_ok=True)
cache = Path(sys.argv[1])
cache.mkdir(parents=True, exist_ok=True)
catalog = json.loads((web / 'catalog.js').read_text('utf8').split('=', 1)[1].strip(' ;\n'))
# Include frequently purchased Apple apps and archived listings that are no longer in the text menu.
ids = list(dict.fromkeys([str(row[1]) for row in catalog] + '375380948 1130498044 6446788829 361285480 361304891 361309726 1146562112 1598433714 1588794674 6502614761 408709785 284417350 640199958 6472498645 427276530 1588151344 364709193 1234793120 377298193 1553473179 903869356'.split()))
upstream = (web.parent / 'UpstreamApps.txt').read_text('utf-8-sig')
ids = list(dict.fromkeys(ids + re.findall(r':\s*(\d{6,15})\s*$', upstream, re.M)))
items = {}

def request(url):
    for attempt in range(3):
        try:
            with urlopen(url, timeout=16) as response:
                return response.read()
        except OSError as error:
            if attempt == 2:
                print('Unavailable', url[:64], error, flush=True)
                return None
            time.sleep(2 ** attempt)

def image(app_id):
    url = items[app_id]['artworkUrl100']
    if not re.match(r'^https://[\w-]+\.mzstatic\.com/', url):
        return
    path = icons / (app_id + '.webp')
    if path.exists():
        return
    data = request(url)
    if not data:
        return
    with Image.open(BytesIO(data)) as img:
        if img.width == img.height and 60 <= img.width <= 512:
            img.convert('RGB').resize((100, 100), Image.Resampling.LANCZOS).save(path, quality=92, method=5)

last = 0
with ThreadPoolExecutor(max_workers=7) as workers:
    tasks = []
    for region in ['us', 'ru', 'kz', 'tr', 'ua', 'de']:
        missing = [key for key in ids if key not in items]
        for start in range(0, len(missing), 50):
            group = missing[start:start+50]
            url = 'https://itunes.apple.com/lookup?country=' + region + '&id=' + ','.join(group)
            path = cache / (region + '-' + sha256(url.encode()).hexdigest()[:12] + '.json')
            if not path.exists():
                time.sleep(max(0, last + 3.2 - time.monotonic()))
                last = time.monotonic()
                body = request(url)
                if not body:
                    continue
                json.loads(body)
                path.write_bytes(body)
            for row in json.loads(path.read_bytes())['results']:
                key = str(row['trackId'])
                if key in group and key not in items and row.get('artworkUrl100'):
                    items[key] = row
                    tasks.append(workers.submit(image, key))
        print(region, 'found', len(items), flush=True)
    for task in tasks:
        task.result()

available = json.loads((web/'covers.js').read_text('utf8').split('=', 1)[1].strip(' ;\n'))
available = {key: value for key, value in available.items() if (icons/(key+'.webp')).exists()}
available.update({key: items[key]['bundleId'] for key in ids if key in items and items[key].get('bundleId') and (icons/(key+'.webp')).exists()})
for path in icons.glob('*.webp'):
    if path.stem.isdecimal():
        available.setdefault(path.stem, '')
(web/'covers.js').write_text('const covers = '+json.dumps(available, separators=(',', ':'))+';\n', 'utf8')
(cache/'missing.json').write_text(json.dumps([key for key in ids if key not in available]), 'utf8')
print('Packaged', len(available), 'icons')
