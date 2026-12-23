class Pcm extends AudioWorkletProcessor {
  constructor() { super(); this.chunk=new Int16Array(512); this.offset=0 }
  process(inputs) {
    const channels=inputs[0];
    if (!channels.length) return true;
    for(let i=0;i<channels[0].length;i++){
      let sum=0;
      for(const channel of channels) sum+=channel[i];
      this.chunk[this.offset++]=Math.round(Math.max(-1,Math.min(1,sum/channels.length))*32767);
      if(this.offset===512){this.port.postMessage(this.chunk);this.offset=0}
    }
    return true;
  }
}
registerProcessor('pcm', Pcm);
