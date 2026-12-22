"""Read Pedal Tracker's parameter declarations into Core/PedalTracker.layout.txt.
usage: python3 -I tools/gen_layout.py path/to/PedalTracker.cs Core/PedalTracker.layout.txt
Run it again when Pedal Tracker gains a parameter. One line each: group|type|name|description|min|max|novalue|default|flags"""
import re, sys
src = open(sys.argv[1], encoding='utf-8-sig').read().replace('\r\n', '\n')
ver = re.search(r'VERSION\s*=\s*"([^"]+)"', src)
out = []
for m in re.finditer(r'\[ParameterDecl\(((?:"(?:[^"\\]|\\.)*"|[^"])*?)\)\]\s*public (bool|int|void) \w+(\s*\((\w+))?', src):
    d, ty, _, first = m.groups()
    def g(k):
        q = re.search(r'\b' + k + r'\s*=\s*"((?:[^"\\]|\\.)*)"', d) or re.search(r'\b' + k + r'\s*=\s*(\(int\)Interp\.Cubic|[\w.]+)', d)
        return q.group(1) if q else None
    def num(k, de=0):
        v = g(k)
        if v is None: return de
        v = {'true': '1', 'false': '0', 'Models.DEFAULT': '2', '(int)Interp.Cubic': '2', 'MAX_WAVE': '200'}.get(v, v)
        return int(v, 0)
    track = ty == 'void'; name = g('Name'); flags = 'State'
    if first == 'Note': t, lo, hi, no, de = 'Note', 1, 156, 0, 0
    elif g('IsWaveNumber'): t, lo, hi, no, de, flags = 'Byte', 1, 200, 0, 1, 'Wave State'
    elif ty == 'bool': t, lo, hi, no, de = 'Switch', 0, 1, 255, num('DefValue')
    else:
        vd = re.search(r'ValueDescriptions\s*=\s*new\[\]\s*\{(.*?)\}', d, re.S)
        lo, hi = (0, len(re.findall(r'"[^"]*"', vd.group(1))) - 1) if vd else (num('MinValue'), num('MaxValue'))
        t = 'Word' if hi > 254 else 'Byte'; no = 65535 if t == 'Word' else 255; de = num('DefValue')
    assert '|' not in name + g('Description')
    out.append('|'.join(map(str, ('T' if track else 'G', t, name, g('Description'), lo, hi, no, de, flags))))
open(sys.argv[2], 'w', encoding='utf-8', newline='\n').write('\n'.join(out) + '\n')
print(len([x for x in out if x[0] == 'G']), 'globals', len([x for x in out if x[0] == 'T']), 'track parameters', ver and ver.group(1))
