const fs = require("node:fs"), vm = require("node:vm"), assert = require("node:assert/strict");
const js = fs.readFileSync("share.html","utf8").split("<script>")[1].split("</script>")[0];
async function test(surface, withAudio, expected) {
  let sockets = 0, ended = 0;
  const els = { "#choose": {}, "#stop": {}, "#message": {} };
  const video = {getSettings:()=>({displaySurface:surface}), stop(){ended++}};
  const audio = { stop(){ended++} };
  const media = {getVideoTracks:()=>[video], getAudioTracks:()=>withAudio?[audio]:[], getTracks:()=>withAudio?[video,audio]:[video]};
  const context = {
    document:{querySelector:s=>els[s]},window:{}, location:{hash:"#"+'a'.repeat(32),host:"127.0.0.1:8765"},
    navigator:{ mediaDevices:{getDisplayMedia:async()=>media}},
    AudioContext:class {sampleRate=16000;resume(){} close(){} audioWorklet={addModule:async()=>{}};createMediaStreamSource(){return {}}},
    MediaStream:class{}, AudioWorkletNode:class{}, WebSocket:class {constructor(){sockets++}close(){}}
  };
  vm.runInNewContext(js,context);
  await els["#choose"].onclick();
  assert.equal(sockets,expected);
  if(expected) {assert.equal(video.enabled,false);els["#stop"].onclick()}
  assert.equal(ended,media.getTracks().length);
}
(async()=>{
  await test("monitor",true,0);await test("window",true,0);await test("browser",false,0);
  await test(undefined,true,0);await test("browser",true,1);
  let pcm,packet;
  vm.runInNewContext(fs.readFileSync("audio.js","utf8"),{AudioWorkletProcessor:class{},registerProcessor:(_,P)=>pcm=new P()});
  pcm.port={postMessage:data=>packet=data};
  pcm.process([[new Float32Array(512).fill(1),new Float32Array(512).fill(0)]]);
  assert.equal(packet.length,512);assert.equal(packet[0],16384);
  console.log("Capture selection and PCM checks passed");
})().catch(e=>{console.error(e);process.exitCode=1});
