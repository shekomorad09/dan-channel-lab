import json,re,sys
src=open(sys.argv[1],encoding='utf-8-sig').read()
def tokens(name):
    m=re.search(name+r'\(\)\s*\{(.*?)\n        \}',src,re.S)
    return {k:'#%02X%02X%02X'%(int(r,16),int(g,16),int(b,16)) for k,r,g,b in re.findall(r't\.(\w+) = C\(0x([0-9A-Fa-f]+), 0x([0-9A-Fa-f]+), 0x([0-9A-Fa-f]+)\)',m.group(1))}
W,H=1366,768; SB=300
scene={"canvas":{"w":W,"h":H},"tokens":{"light":tokens('Light'),"dark":tokens('Dark')},
"layout":{"sidebar":{"x":W-SB,"y":0,"w":SB,"h":H},"chat":{"x":0,"y":0,"w":W-SB,"h":H},
"header":{"x":0,"y":0,"w":W-SB,"h":60},"composer":{"x":16,"y":H-120,"w":W-SB-32,"h":52,"radius":26},
"chips":{"x":16,"y":H-60,"w":W-SB-32,"h":36},
"cards":[{"name":n,"x":W-SB+12,"y":y,"w":SB-24,"h":h,"radius":14} for n,y,h in
[("identity",12,64),("status",84,118),("device",210,180),("queue",398,80),("events",486,170),("user",664,60)]],
"bubbles":[{"name":"dan","x":W-SB-576,"y":84,"w":560,"h":84,"radius":16},
{"name":"terminal","x":W-SB-576,"y":180,"w":560,"h":120,"radius":12},
{"name":"sherif","x":90,"y":316,"w":420,"h":72,"radius":16},
{"name":"approval","x":W-SB-516,"y":404,"w":500,"h":130,"radius":14}]},
"radii":{"small":6,"card":12,"bubble":16,"pill":999},
"type_pt":{"title":13,"card_title":11,"body":10.5,"secondary":9,"time":8.25,"code":9.75}}
json.dump(scene,open('scene.json','w'),ensure_ascii=False,indent=1)
print('scene.json tokens',len(scene['tokens']['light']),len(scene['tokens']['dark']))
