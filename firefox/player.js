(() => {
  const players = [...document.querySelectorAll("video,audio")].filter(el=>!el.paused && !el.ended && el.readyState>=2);
  globalThis.translatorPlayers=players;
  if(!globalThis.translatorListener){
    globalThis.translatorListener=true;
    browser.runtime.onConnect.addListener(port=>{
      if(port.name!=="translator-audio")return;
      let stream,ctx,processor,source,player,timer,closed=false;
      function stop(){
        if(closed)return;
        closed=true;
        clearInterval(timer);
        window.removeEventListener("pagehide",stop);
        player?.removeEventListener("ended",stop);
        player?.removeEventListener("emptied",stop);
        if(processor){processor.onaudioprocess=null;processor.disconnect()}
        source?.disconnect();
        stream?.getTracks().forEach(t=>t.stop());
        ctx?.close();
        port.disconnect();
      }
      function fail(message){
        if(!closed){port.postMessage({error:message});setTimeout(stop,100)}
      }
      port.onDisconnect.addListener(stop);
      port.onMessage.addListener(async ({index})=>{
        if(player||closed)return;
        try{
          player=globalThis.translatorPlayers[index];
          if(!player?.isConnected || player.paused || player.mediaKeys) throw Error("Choose a playing, unprotected media element.");
          const capture=player.captureStream || player.mozCaptureStream;
          if(!capture) throw Error("This Firefox version cannot capture this player.");
          stream=capture.call(player);
          const track=stream.getAudioTracks()[0];
          if(!track) throw Error("No audio track available.");
          stream.getVideoTracks().forEach(t=>t.stop());
          window.addEventListener("pagehide",stop);
          player.addEventListener("ended",stop);
          player.addEventListener("emptied",stop);
          track.onended=stop;
          ctx=new AudioContext();
          source=ctx.createMediaStreamSource(new MediaStream([track]));
          processor=ctx.createScriptProcessor(2048,1,1);
          let phase=0,sum=0,count=0,lastSound=Date.now();
          let frames=0;
          processor.addEventListener("audioprocess",e=>{
            if(closed)return;
            try {
            frames++;
            const input=e.inputBuffer.getChannelData(0);
            const pcm=new Int16Array(Math.ceil(input.length*16000/ctx.sampleRate)+1);
            let n=0,peak=0;
            for(let i=0;i<input.length;i++){
              const value=input[i];
              sum+=value;count++;phase+=16000;peak=Math.max(peak,Math.abs(value));
              if(phase>=ctx.sampleRate){
                phase-=ctx.sampleRate;
                pcm[n++]=Math.round(Math.min(1,Math.max(-1,sum/count))*32767);
                count=0;sum=0;
              }
            }
            if(peak>0.0001)lastSound=Date.now();
            if(n)port.postMessage({samples:Array.from(pcm.subarray(0,n))});
            }catch(err){fail(err.message)}
          });
          source.connect(processor);processor.connect(ctx.destination);
          port.postMessage({status:"Preparing player audio…"});
          setTimeout(()=>{
            if(!closed&&!frames)port.postMessage({status:"No audio frames ("+ctx.state+"). Click play on the video and try again."});
          },2500);
          timer=setInterval(()=>{
            if(!player.isConnected)return stop();
            if(player.paused)lastSound=Date.now();
            if(Date.now()-lastSound>30000)fail("No audio for 30 seconds. The player may block capture.");
          },1000);
          await ctx.resume();
        }catch(e){fail(e.message)}
      });
    });
  }
  return players.map((p,i)=>[p.localName==="video"?"Video":"Audio",i+1,p.videoWidth?p.videoWidth+"×"+p.videoHeight:"",p.getAttribute("aria-label")||p.title||""].filter(Boolean).join(" "));
})()
