import json, zlib, struct, base64, sys
OUT = sys.argv[1]
def png(w,h):
    raw=b''.join(b'\x00'+bytes([200,150,100,255])*w for _ in range(h))
    def ch(t,d):
        c=struct.pack('>I',len(d))+t+d
        return c+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
    return b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+ch(b'IDAT',zlib.compress(raw))+ch(b'IEND',b'')
theme={"name":"Unit","accent":"#AABBCC","surface":"#222222","background":"#111111"}
def clip(**k):
    c={"name":"Idle","file":"sheet.png","frameWidth":2,"frameHeight":2,"columns":2,"frameCount":3,"fps":12}
    c.update(k); return c
def man(v=2,**k):
    m={"schemaVersion":v,"id":"unit-pet","name":"Unit Pet","description":"d","theme":dict(theme),"animations":[clip()]}
    m.update(k); return m
SHEET={"sheet.png":[4,4]}
cases=[]
def ok(n,m,files=SHEET,why=""):
    c={"name":n,"expect":"valid","manifest":m,"files":files}
    if why: c["why"]=why
    cases.append(c)
def bad(n,m,files=SHEET,why="",archive=None,strict=True):
    c={"name":n,"expect":"invalid","manifest":m,"files":files}
    if why: c["why"]=why
    if archive: c["archive"]=archive
    if not strict: c["strictErrorType"]=False
    cases.append(c)
def mod(f,v=2):
    m=man(v); f(m); return m
def drop(key):
    m=man(); del m[key]; return m
ok("minimal-v1",man(1))
ok("v2-with-viewport",man(2,animations=[clip(viewport={"x":-1,"y":-1,"width":4,"height":4})]))
ok("v3-with-neutral",man(3,neutral={"file":"neutral.png","blendFrames":2,"viewport":{"x":0,"y":0,"width":4,"height":4}}),{"sheet.png":[4,4],"neutral.png":[4,4]})
ok("segmented-sheets",man(2,animations=[clip(file=None,sheets=[{"file":"a.png","frames":2},{"file":"b.png","frames":1}])]),{"a.png":[4,2],"b.png":[4,2]},"frames per sheet sum to frameCount; each sheet is frameWidth*columns wide and ceil(frames/columns)*frameHeight tall")
ok("nested-png-path-and-uppercase-extension",man(2,animations=[clip(file="art/sheet_1.PNG")]),{"art/sheet_1.PNG":[4,4]})
ok("uppercase-hex-colour",mod(lambda m:m["theme"].update(accent="#aAbBcC")))
ok("id-49-chars",mod(lambda m:m.update(id="a"*49)),why="regex allows 1..49 chars")
ok("display-scale-out-of-range-ignored",man(2,displayScale=9.0),why="out-of-range displayScale is silently dropped, not an error")
ok("24-animations",man(2,animations=[clip(name=f"a{i}") for i in range(24)]))
ok("grid-boundaries",man(2,animations=[clip(frameWidth=1,frameHeight=1,columns=64,frameCount=64,fps=60)]),{"sheet.png":[64,1]})
bad("schema-version-0",man(0)); bad("schema-version-4",man(4)); bad("schema-version-missing",drop("schemaVersion"))
bad("v3-requires-neutral",man(3))
bad("id-uppercase",mod(lambda m:m.update(id="Unit-Pet")))
bad("id-50-chars",mod(lambda m:m.update(id="a"*50)),why="field length cap is 50 but the id pattern caps at 49")
bad("id-51-chars",mod(lambda m:m.update(id="a"*51)))
bad("id-leading-hyphen",mod(lambda m:m.update(id="-pet")))
bad("id-path-separator",mod(lambda m:m.update(id="../pet")))
bad("id-empty",mod(lambda m:m.update(id="")))
bad("id-reserved-bundled",mod(lambda m:m.update(id="klyaksa")),why="ids of bundled pets (klyaksa) are reserved")
bad("name-missing",drop("name"))
bad("name-61-chars",mod(lambda m:m.update(name="n"*61)))
bad("name-blank",mod(lambda m:m.update(name="   ")))
bad("description-301-chars",mod(lambda m:m.update(description="d"*301)))
bad("theme-missing",drop("theme"))
bad("theme-name-36-chars",mod(lambda m:m["theme"].update(name="t"*36)))
bad("colour-short-form",mod(lambda m:m["theme"].update(accent="#FFF")))
bad("colour-no-hash",mod(lambda m:m["theme"].update(surface="222222")))
bad("colour-not-hex",mod(lambda m:m["theme"].update(background="#GGGGGG")))
bad("animations-empty",man(2,animations=[]))
bad("animations-25",man(2,animations=[clip(name=f"a{i}") for i in range(25)]))
bad("animations-duplicate-name",man(2,animations=[clip(name="Idle"),clip(name="idle")]),why="animation names are unique, case-insensitive")
bad("frame-width-0",man(2,animations=[clip(frameWidth=0)]))
bad("frame-width-2049",man(2,animations=[clip(frameWidth=2049)]),{"sheet.png":[4098,4]})
bad("columns-65",man(2,animations=[clip(columns=65)]),{"sheet.png":[130,2]})
bad("frame-count-481",man(2,animations=[clip(frameCount=481)]))
bad("fps-0",man(2,animations=[clip(fps=0)]))
bad("fps-61",man(2,animations=[clip(fps=61)]))
bad("frame-width-fractional",man(2,animations=[clip(frameWidth=2.5)]),why="not an integer; must be rejected (the Windows reader currently throws FormatException instead of InvalidDataException)",strict=False)
bad("png-size-mismatch-width",man(),{"sheet.png":[5,4]},"sheet must be exactly frameWidth*columns wide")
bad("png-size-mismatch-height",man(),{"sheet.png":[4,2]},"sheet must be ceil(frameCount/columns)*frameHeight tall")
bad("path-traversal",man(2,animations=[clip(file="../escape.png")]),{"../escape.png":[4,4]})
bad("path-traversal-nested",man(2,animations=[clip(file="a/../../escape.png")]),{"a/../../escape.png":[4,4]})
bad("path-absolute",man(2,animations=[clip(file="/etc/sheet.png")]),{"/etc/sheet.png":[4,4]})
bad("path-backslash",man(2,animations=[clip(file="a\\sheet.png")]),{"a\\sheet.png":[4,4]})
bad("path-drive-letter",man(2,animations=[clip(file="C:/sheet.png")]),{"C:/sheet.png":[4,4]})
bad("path-not-png",man(2,animations=[clip(file="sheet.gif")]),{"sheet.gif":[4,4]})
bad("path-file-missing-in-archive",man(),{})
bad("viewport-empty-width",man(2,animations=[clip(viewport={"x":0,"y":0,"width":0,"height":2})]))
bad("viewport-outside-frame",man(2,animations=[clip(viewport={"x":2,"y":0,"width":2,"height":2})]),why="x >= frameWidth: the viewport must intersect the frame")
bad("viewport-coordinate-too-large",man(2,animations=[clip(viewport={"x":9000,"y":0,"width":2,"height":2})]))
bad("sheets-frame-sum-mismatch",man(2,animations=[clip(file=None,sheets=[{"file":"a.png","frames":1},{"file":"b.png","frames":1}])]),{"a.png":[4,2],"b.png":[4,2]})
bad("sheets-empty",man(2,animations=[clip(file=None,sheets=[])]))
bad("neutral-blend-frames-9",man(3,neutral={"file":"neutral.png","blendFrames":9}),{"sheet.png":[4,4],"neutral.png":[4,4]})
bad("archive-no-manifest",man(),archive={"omitManifest":True})
bad("archive-duplicate-entry",man(),archive={"duplicateManifest":True},why="duplicate zip entry names are rejected")
bad("archive-manifest-over-64KiB",man(),archive={"manifestPadBytes":70000},why="manifest.json larger than 65536 bytes")
def clean(o):
    if isinstance(o,dict): return {k:clean(v) for k,v in o.items() if v is not None}
    if isinstance(o,list): return [clean(x) for x in o]
    return o
doc={"version":1,"description":"Language-neutral .pet manifest validation vectors. Each case is a zip with manifest.json plus PNG files. files maps zip entry name to [width,height] of an RGBA PNG to synthesise. archive (optional) carries archive-level mutations: omitManifest, duplicateManifest, manifestPadBytes (extra bytes of JSON whitespace appended). expect is valid or invalid; strictErrorType=false means the exact error class is not asserted. Rules: SPEC.md, section .pet format; reference: Pets/PetPackages.cs.","reservedIds":["klyaksa"],"cases":clean(cases)}
with open(OUT+"/pet-manifest.json","w",encoding="utf-8",newline="\n") as f:
    json.dump(doc,f,indent=2,ensure_ascii=False); f.write("\n")

def r(t,**k):
    d={"kind":"run","text":t}; d.update(k); return d
def tb(*i): return {"kind":"text","inlines":list(i)}
P=base64.b64encode(png(2,2)).decode()
n=[]
def nc(name,blocks,expected=None,why=""):
    c={"name":name,"blocks":blocks}
    if expected is not None: c["expected"]=expected
    if why: c["why"]=why
    n.append(c)
nc("plain-text",[tb(r("Hello"))])
nc("empty-paragraph",[tb()])
nc("inline-styles",[tb(r("a",bold=True),r("b",italic=True),r("c",underline=True),r("d",strike=True),r("e",bold=True,italic=True,underline=True,strike=True))])
nc("line-break",[tb(r("one"),{"kind":"line"},r("two"))])
nc("checkboxes",[tb({"kind":"check","checked":True},r(" done")),tb({"kind":"check"},r(" todo"))])
nc("inline-mono",[tb(r("x "),r("code",mono=True),r(" y"))])
nc("font-size",[tb(r("big",size=22))])
nc("font-size-clamped",[tb(r("huge",size=100),r("tiny",size=2))],[tb(r("huge",size=48),r("tiny",size=8))],"run sizes are clamped to 8..48 on write")
nc("bullet-list",[{"kind":"list","items":[[tb(r("a"))],[tb(r("b"))]]}])
nc("numbered-list-nested",[{"kind":"list","numbered":True,"items":[[tb(r("a")),{"kind":"list","items":[[tb(r("a1"))]]}],[tb(r("b"))]]}])
nc("code-block",[{"kind":"code","inlines":[r("let x = 1;"),{"kind":"line"},r("let y = 2;")]}])
nc("consecutive-code-blocks-merge",[{"kind":"code","inlines":[r("a")]},{"kind":"code","inlines":[r("b")]}],[{"kind":"code","inlines":[r("a"),{"kind":"line"},r("b")]}],"adjacent code blocks read back as one block joined by a line inline")
nc("table-2x2",[{"kind":"table","columns":2,"items":[[tb(r("h1"))],[tb(r("h2"))],[tb(r("a"))],[tb(r("b"))]]}])
nc("table-empty-cell-normalised",[{"kind":"table","columns":2,"items":[[tb(r("h1"))],[],[tb(r("a"))],[tb(r("b"))]]}],[{"kind":"table","columns":2,"items":[[tb(r("h1"))],[tb()],[tb(r("a"))],[tb(r("b"))]]}],"a cell with no blocks reads back as one empty text block")
nc("image-custom-width",[tb({"kind":"image","png":P,"width":40})],why="png is base64 of the original bytes; the round trip must preserve them exactly")
nc("image-default-width",[tb({"kind":"image","png":P})],[tb({"kind":"image","png":P,"width":2})],"without width the reader reports the displayed width (a 2x2 image is shown at natural size)")
nc("mixed-document",[tb(r("Title",bold=True,size=22)),{"kind":"list","items":[[tb({"kind":"check","checked":True},r(" item"))]]},{"kind":"code","inlines":[r("x")]},tb(r("end"))])
nc("unicode-text",[tb(r("Привет, мир — \u00e9\u4e2d\U0001F600"))])
doc={"version":1,"description":"Language-neutral sticky-note content model round-trip vectors. blocks are written to a note document and read back; the result must equal expected (default: blocks). Block: kind text|code|list|table, inlines[], items[][] (list items / table cells, each a block array), numbered (lists), columns (tables). Inline: kind run|line|check|image, text, bold, italic, underline, strike, checked, mono, size, png (base64), width. Omitted booleans are false. Reference: Notes/StickyNoteContent.cs (BlockData, InlineData).","cases":n}
with open(OUT+"/note-content.json","w",encoding="utf-8",newline="\n") as f:
    json.dump(doc,f,indent=2,ensure_ascii=False); f.write("\n")
print(len(cases),len(n))
