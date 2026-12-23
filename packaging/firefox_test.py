"""Run on an isolated CI runner. Two local players emit different test tones."""
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Thread, Event
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json, math, re, struct, wave, zipfile
from selenium import webdriver
from selenium.webdriver.support.ui import WebDriverWait
from websockets.sync.server import serve

sound = bytearray()
received = Event()
def listener(ws):
    origin = ws.request.headers.get("Origin","")
    print("Firefox source scheme", origin.split(":")[0],flush=True)
    assert re.fullmatch(r"moz-extension://[0-9a-f-]{36}",origin)
    assert ws.request.path == "/stream/" + "a"*32
    for chunk in ws:
        assert isinstance(chunk,bytes) and len(chunk)<=4096
        sound.extend(chunk)
        if len(sound)>48000:
            received.set()
            return

with TemporaryDirectory() as temp, serve(listener,"127.0.0.1",0) as server:
    root=Path(temp)
    Thread(target=server.serve_forever,daemon=True).start()
    port=server.socket.getsockname()[1]
    for note in (440,880):
        with wave.open(str(root/f"{note}.wav"),"wb") as w:
            w.setparams((1,2,48000,0,"NONE","not compressed"))
            w.writeframes(b"".join(struct.pack("<h",int(18000*math.sin(2*math.pi*note*i/48000))) for i in range(48000*5)))
    (root/"index.html").write_text('<audio loop src="/440.wav"></audio><audio loop src="/880.wav"></audio><button onclick="document.querySelectorAll(\'audio\').forEach(p=>p.play())">Play</button>')
    class Fixture(SimpleHTTPRequestHandler):
        def do_POST(self):
            print("Fixture:",self.rfile.read(int(self.headers["Content-Length"]))[:500],flush=True)
            self.send_response(200)
            self.end_headers()
    http=ThreadingHTTPServer(("127.0.0.1",0),partial(Fixture,directory=temp))
    Thread(target=http.serve_forever,daemon=True).start()
    page=f"http://127.0.0.1:{http.server_port}/"
    with zipfile.ZipFile(root/"fixture.xpi","w") as z:
        for f in Path("firefox").iterdir():
            if f.name=="manifest.json":
                m=json.loads(f.read_text(encoding="utf-8-sig"))
                m["permissions"].append("http://127.0.0.1/*")
                m["background"]["scripts"].append("fixture.js")
                z.writestr(f.name,json.dumps(m))
            elif f.name=="popup.html":
                z.writestr(f.name,f.read_text()+"<script src='activate.js'></script>")
            else: z.write(f,f.name)
        z.writestr("fixture.js","browser.windows.create({url:browser.runtime.getURL('popup.html'),type:'popup',focused:false});")
        z.writestr("activate.js", """
          window.fixture=async()=>{
            const tabs=await browser.tabs.query({url:"http://127.0.0.1/*"});
            const t=tabs.find(t=>t.url===%s);
            const [list]=await browser.tabs.executeScript(t.id,{file:"player.js"});
            if(list.length!==2)throw Error("Expected two players: "+JSON.stringify(list));
            return browser.runtime.sendMessage({op:"start",tabId:t.id,index:1,link:"http://127.0.0.1:%s/#%s"});
          };
          const report=x=>fetch(%s,{method:"POST",body:JSON.stringify(x)});
          window.fixture().then(report).catch(e=>report(e.message));
          setTimeout(async()=>report((await browser.runtime.sendMessage({op:"status"})).message),5000);
        """%(json.dumps(page),port,"a"*32,json.dumps(page)))
    opt=webdriver.FirefoxOptions()
    opt.add_argument("-headless")
    with webdriver.Firefox(options=opt) as driver:
        print("Firefox",driver.capabilities["browserVersion"],flush=True)
        driver.get(page)
        driver.find_element("tag name","button").click()
        wait=WebDriverWait(driver,15)
        wait.until(lambda d:d.execute_script("return [...document.querySelectorAll('audio')].every(a=>a.currentTime>0)"))
        driver.install_addon(str(root/"fixture.xpi"),temporary=True)
        wait.until(lambda d:len(d.window_handles)>1)
        assert received.wait(15),"No PCM received from test player"
        pcm=[n[0] for n in struct.iter_unpack("<h",sound)]
        def amplitude(hz):
            return abs(sum(x*complex(math.cos(i*hz*math.tau/16000),math.sin(i*hz*math.tau/16000)) for i,x in enumerate(pcm)))/len(pcm)
        print("Selected / excluded:",amplitude(880),amplitude(440))
        assert amplitude(880)>500 and amplitude(880)>10*amplitude(440)
    http.shutdown()
