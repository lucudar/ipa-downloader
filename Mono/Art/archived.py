"""Bundle archived artwork for public IDs in the repository list and reported IDs."""
from concurrent.futures import ThreadPoolExecutor
from html import unescape
from io import BytesIO
import json
from pathlib import Path
import re
from sys import argv
from time import sleep
from urllib.error import HTTPError
from urllib.request import Request, urlopen
from PIL import Image

web = Path(__file__).resolve().parents[1] / 'Web'
cache = Path(argv[1])
cache.mkdir(exist_ok=True, parents=True)
source = Path(argv[2]).read_text('utf-8-sig')
reported = ['6796680119', '6775542529', '6737147855', '6740798108', '6741954135', '1480386948']
ids = list(dict.fromkeys(reported + re.findall(r':\s*(\d{6,15})\s*$', source, re.M)))
manifest = web/'covers.js'
icons = json.loads(manifest.read_text('utf8').split('=', 1)[1].strip(' ;\n'))

def load(url):
    with urlopen(Request(url, headers={'User-Agent':'IPA-Downloader-Mono/4.6.1'}), timeout=9) as r:
        return r.read(512000)

def icon(key):
    output = web/'covers'/(key+'.webp')
    if output.exists():
        return key
    source = cache/(key+'-5.html')
    try:
        if not source.exists():
            sleep(.75)
            source.write_bytes(load('https://app.sensortower.com/overview/'+key))
        body = unescape(source.read_text('utf8',errors='replace'))
        match = re.search(r'<meta property="og:image" content="(https://[\w-]+\.mzstatic\.com/image/[^"<>]+)"',body)
        if not match or 'Apple App Store' not in body or '/api/ios/apps/'+key+'?' not in body:
            return None
        raw = load(match[1])
        with Image.open(BytesIO(raw)) as im:
            if im.width != im.height or not 64 <= im.width <= 512:
                return None
            im.convert('RGB').resize((100,100),Image.Resampling.LANCZOS).save(output,quality=94,method=5)
        return key
    except HTTPError as e:
        if e.code in (429,403):
            raise
    except OSError:
        pass
    return None

try:
    with ThreadPoolExecutor(max_workers=3) as pool:
        for result in pool.map(icon, (i for i in ids if i not in icons), chunksize=1):
            if result:
                icons[result]=''
finally:
    for path in (web/'covers').glob('*.webp'):
        icons.setdefault(path.stem,'')
    manifest.write_text('const covers = '+json.dumps(icons,sort_keys=True,separators=(',',':'))+';\n','utf8')
    print('Embedded:',len(icons),'Missing:',len(set(ids)-set(icons)))
