import json, os
from PIL import Image
pairs = ["demo-light.png","demo-dark.png","demo-light-bottom.png","demo-dark-bottom.png"]
out = {"baseline": "artifacts-round4 (approval pending Sherif)", "failBuild": False, "files": {}}
for name in pairs:
    base_p = os.path.join("baseline", name)
    cur_p = name
    if not os.path.exists(base_p) or not os.path.exists(cur_p):
        out["files"][name] = {"error": "missing baseline or current"}
        continue
    a = Image.open(base_p).convert("RGB"); b = Image.open(cur_p).convert("RGB")
    base_size = "%dx%d" % a.size; cur_size = "%dx%d" % b.size
    w = min(a.width, b.width); h = min(a.height, b.height)
    a = a.crop((0,0,w,h)); b = b.crop((0,0,w,h))
    pa = list(a.getdata()); pb = list(b.getdata())
    diff = 0; total_abs = 0
    for x, y in zip(pa, pb):
        d = max(abs(x[0]-y[0]), abs(x[1]-y[1]), abs(x[2]-y[2]))
        total_abs += d
        if d > 16: diff += 1
    out["files"][name] = {
        "comparedSize": "%dx%d" % (w,h),
        "baselineSize": base_size, "currentSize": cur_size, "sizeMismatch": (base_size != cur_size),
        "changedPixelsPct": round(100.0*diff/len(pa), 3),
        "meanMaxChannelDiff": round(total_abs/len(pa), 3),
    }
json.dump(out, open("pixel-diff.json","w"), ensure_ascii=False, indent=1)
print(json.dumps(out, ensure_ascii=False))
