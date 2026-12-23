let current=null, link="", message="";
function finish(s,reason) {
  if (!s || s!==current) return;
  current=null; message=reason;
  browser.browserAction.setBadgeText({text:""});
  s.socket?.close(); s.port?.disconnect();
}
browser.runtime.onMessage.addListener(async (msg, sender)=>{
  if (sender.url!==browser.runtime.getURL("popup.html")) return;
  if (msg.op==="status") return {active:!!current,link,message};
  if (msg.op==="stop") {finish(current,"Sharing stopped.");return;}
  if (msg.op!=="start"||current) return {error:"Stop the current session first."};
  const match=/^http:\/\/127\.0\.0\.1:(\d{1,5})\/#([a-f0-9]{32})$/.exec(msg.link);
  if (!match || +match[1]<1024 || +match[1]>65535) return {error:"Use Copy link in the Translator desktop app."};
  const s=current={};
  try {
    const socket=s.socket=new WebSocket("ws://127.0.0.1:"+match[1]+"/stream/"+match[2]);
    await new Promise((resolve,reject)=>{
      const timer=setTimeout(()=>reject(Error("Connection timed out.")),5000);
      socket.onopen=()=>{clearTimeout(timer);resolve()};
      socket.onclose=socket.onerror=()=>{clearTimeout(timer);reject(Error("Open Translator 1.1 or later and copy a fresh link."))};
    });
    socket.onclose=()=>finish(s,"Desktop connection closed.");
    const port=s.port=browser.tabs.connect(msg.tabId,{name:"translator-audio",frameId:0});
    port.onDisconnect.addListener(()=>finish(s,"Player disconnected."));
    port.onMessage.addListener(data=>{
      if (Array.isArray(data.samples)) {
        message="Sharing player audio. Stop here before choosing another.";
        if(socket.readyState===1 && socket.bufferedAmount<16000) socket.send(new Int16Array(data.samples));
      } else if (data.status) message=data.status;
      else if (data.error) finish(s,data.error);
    });
    port.postMessage({index:msg.index});
    link=msg.link;
    message="Sharing one player. Stop here before choosing another.";
    browser.browserAction.setBadgeText({text:"ON"});
    return {ok:true};
  } catch(e){finish(s,e.message);return {error:e.message}}
});
