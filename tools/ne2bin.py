# Natural Earth admin-0 GeoJSON -> compact gzip binary for KiwiSDR Accessible.
# Format (little endian): int32 count; per country: str name, str iso2, str aliases ('|' joined, lower case),
# int32 rings; per ring: int32 points, then points as int16 lon,lat in hundredths of a degree,
# the first absolute and the rest as differences. Strings: int16 byte length + UTF-8.
import json, struct, sys, gzip
src, out = sys.argv[1], sys.argv[2]
d = json.load(open(src, encoding='utf-8'))
rename = {"United States of America": "United States", "People's Republic of China": "China",
          "Turkish Republic of Northern Cyprus": "Northern Cyprus", "The Bahamas": "Bahamas", "The Gambia": "Gambia",
          "Federated States of Micronesia": "Micronesia"}
alias_fields = ['NAME', 'NAME_LONG', 'ADMIN', 'FORMAL_EN', 'NAME_ALT', 'NAME_CIAWF', 'NAME_SORT', 'NAME_EN', 'NAME_DE', 'NAME_ES',
                'NAME_FR', 'NAME_IT', 'NAME_NL', 'NAME_PL', 'NAME_PT', 'NAME_SV', 'NAME_HU', 'NAME_TR', 'NAME_ID', 'NAME_VI']
def s(b, t):
    e = t.encode('utf-8'); b += struct.pack('<h', len(e)) + e
buf = bytearray(); feats = d['features']; buf += struct.pack('<i', len(feats)); npts = 0
for f in feats:
    p = f['properties']; name = rename.get(p['NAME_EN'], p['NAME_EN'])
    al = sorted({str(p[k]).strip().lower() for k in alias_fields if p.get(k)} - {name.lower()})
    s(buf, name); s(buf, p['ISO_A2_EH'] if p['ISO_A2_EH'] != '-99' else ''); s(buf, '|'.join(al))
    g = f['geometry']; polys = [g['coordinates']] if g['type'] == 'Polygon' else g['coordinates']
    rings = []
    for poly in polys:
        for ring in poly:
            q = []
            for lon, lat in ring:
                pt = (round(lon * 100), round(lat * 100))
                if not q or q[-1] != pt: q.append(pt)
            if len(q) >= 4: rings.append(q)
    buf += struct.pack('<i', len(rings))
    for q in rings:
        buf += struct.pack('<i', len(q)); px = py = 0
        for i, (x, y) in enumerate(q):
            buf += struct.pack('<hh', x - px, y - py) if i else struct.pack('<hh', x, y); px, py = x, y
        npts += len(q)
open(out, 'wb').write(gzip.compress(bytes(buf), 9))
print(len(feats), 'countries', npts, 'points', len(buf), 'bytes raw')
