const $ = id => document.querySelector(id);
const send = message => browser.runtime.sendMessage(message);
let tabId;
async function init() {
  const state = await send({op:"status"});
  $("#status").textContent = state.message;
  if (state.active) { $("#stop").hidden = false; return; }
  const [tab] = await browser.tabs.query({active:true,currentWindow:true});
  tabId = tab.id;
  const [players] = await browser.tabs.executeScript(tabId,{file:"player.js"});
  if (!players.length) throw Error("Play audio or video in this tab, then reopen Translator. Embedded or protected players may be unavailable.");
  players.forEach((name,i)=>$("#player").add(new Option(name,i)));
  if (state.link) $("#url").value=state.link;
  $("form").hidden=false;
}
function error(e){$("#status").textContent=e.message}
$("form").onsubmit=async e=>{
  e.preventDefault();
  try {
    const result=await send({op:"start",tabId,link:$("#url").value.trim(),index:+$("#player").value});
    if (result.error) throw Error(result.error);
    $("form").hidden=true; $("#stop").hidden=false;
    $("#status").textContent="Sharing this player. You can close this popup.";
  } catch(e){ error(e) }
};
$("#stop").onclick=async()=>{await send({op:"stop"});window.close()};
init().catch(error);
