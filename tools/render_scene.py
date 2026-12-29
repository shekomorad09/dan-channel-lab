import json
from PIL import Image,ImageDraw,ImageFont
s=json.load(open('scene.json')); L=s['layout']
def font(sz,bold=False):
    for p in [r'C:\Windows\Fonts\segoeuib.ttf' if bold else r'C:\Windows\Fonts\segoeui.ttf','/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf']:
        try: return ImageFont.truetype(p,sz)
        except: pass
    return ImageFont.load_default()
for theme in ('light','dark'):
    t=s['tokens'][theme]; img=Image.new('RGB',(1366,768),t['ChatBg']); d=ImageDraw.Draw(img)
    sb=L['sidebar']; d.rectangle([sb['x'],0,1366,768],fill=t['SidebarBg'])
    for c in L['cards']:
        d.rounded_rectangle([c['x'],c['y'],c['x']+c['w'],c['y']+c['h']],14,fill=t['Surface'],outline=t['Border'])
        d.text((c['x']+c['w']-16,c['y']+12),c['name'],fill=t['Text'],font=font(17,True),anchor='ra')
    d.ellipse([1046-300+250,10,1046-300+286,46],fill=t['AvatarStart'])
    d.text((900,18),'Dan Channel',fill=t['Text'],font=font(22,True))
    b=L['bubbles'][0]; d.rounded_rectangle([b['x'],b['y'],b['x']+b['w'],b['y']+b['h']],16,fill=t['Surface'],outline=t['Border'])
    d.text((b['x']+b['w']-16,b['y']+14),'Dan bubble (scene render)',fill=t['Text'],font=font(17),anchor='ra')
    b=L['bubbles'][1]; d.rounded_rectangle([b['x'],b['y'],b['x']+b['w'],b['y']+b['h']],12,fill=t['TerminalBody'])
    d.rounded_rectangle([b['x'],b['y'],b['x']+b['w'],b['y']+34],12,fill=t['TerminalHead'])
    d.text((b['x']+16,b['y']+48),'ping {}',fill=t['TerminalText'],font=font(16))
    d.text((b['x']+16,b['y']+82),'done - pong',fill=t['TerminalSuccess'],font=font(16))
    b=L['bubbles'][2]; d.rounded_rectangle([b['x'],b['y'],b['x']+b['w'],b['y']+b['h']],16,fill=t['MyBubble'])
    d.text((b['x']+16,b['y']+14),'Sherif bubble',fill=t['Text'],font=font(17))
    b=L['bubbles'][3]; d.rounded_rectangle([b['x'],b['y'],b['x']+b['w'],b['y']+b['h']],14,fill=t['WarningBg'],outline=t['WarningBorder'])
    d.text((b['x']+b['w']-16,b['y']+14),'Approval card',fill=t['WarningText'],font=font(18,True),anchor='ra')
    d.rounded_rectangle([b['x']+b['w']-150,b['y']+b['h']-52,b['x']+b['w']-16,b['y']+b['h']-14],19,fill=t['Primary'])
    d.text((b['x']+b['w']-83,b['y']+b['h']-44),'Approve',fill=t['OnPrimary'],font=font(16),anchor='ma')
    d.rounded_rectangle([b['x']+16,b['y']+b['h']-52,b['x']+150,b['y']+b['h']-14],19,outline=t['Danger'],width=2)
    d.text((b['x']+83,b['y']+b['h']-44),'Reject (default)',fill=t['Danger'],font=font(15),anchor='ma')
    c=L['composer']; d.rounded_rectangle([c['x'],c['y'],c['x']+c['w'],c['y']+c['h']],26,fill=t['Surface'],outline=t['Border'])
    d.ellipse([c['x']+6,c['y']+4,c['x']+50,c['y']+48],fill=t['Primary'])
    d.polygon([(c['x']+36,c['y']+16),(c['x']+20,c['y']+26),(c['x']+36,c['y']+36)],fill=t['OnPrimary'])
    d.text((c['x']+c['w']-16,c['y']+14),'Composer...',fill=t['SecondaryText'],font=font(17),anchor='ra')
    for i,label in enumerate(['chat','command','code']):
        x=c['x']+c['w']-110-i*118
        d.rounded_rectangle([x,L['chips']['y'],x+104,L['chips']['y']+34],17,fill=t['Primary'] if i==0 else t['Tonal'])
        d.text((x+52,L['chips']['y']+7),label,fill=t['OnPrimary'] if i==0 else t['Text'],font=font(15),anchor='ma')
    img.save('scene-%s.png'%theme); print('scene-%s.png'%theme,img.size)
