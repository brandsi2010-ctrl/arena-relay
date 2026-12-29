const assert=require("node:assert/strict"), {spawn}=require("node:child_process");
const proc=spawn("dotnet",["bin/Release/net10.0/Arena.dll"],{env:{...process.env,Logging__LogLevel__Default:"Warning"},stdio:"inherit"});
const base="http://127.0.0.1:3100", sleep=n=>new Promise(r=>setTimeout(r,n));
async function list(){return (await fetch(base+"/rooms")).json()}
async function client(data){
 const w=new WebSocket("ws://127.0.0.1:3100/match"), q=[];
 w.binaryType="arraybuffer";w.closed=false;w.onclose=()=>w.closed=true;
 w.onmessage=e=>q.push(typeof e.data==="string"?JSON.parse(e.data):{op:"bin",data:Buffer.from(e.data)});
 const send=d=>w.send(JSON.stringify(d));
 w.onopen=()=>send(data);
 async function get(op){
  for(let i=0;i<200;i++){let n=q.findIndex(d=>d.op===op);if(n>=0)return q.splice(n,1)[0];await sleep(10)}
  throw Error("missing "+op);
 }
 return {w,send,get};
}
(async()=>{
 for(let i=0;i<100;i++){try{await list();break}catch{await sleep(100)}}
 assert.deepEqual(await list(),[]);
 const a=await client({op:"create",title:"Room A",name:"A"});
 await a.get("joined");
 const [room]=await list();assert.equal(room.title,"Room A");assert.equal(room.locked,false);
 const join={op:"join",code:room.code};
 const ps=[a];
 for(let i=1;i<=9;i++){const p=await client({...join,name:"P"+i});await p.get("joined");ps.push(p)}
 const roster=(await ps[9].get("roster")).roster;
 assert.equal(roster.filter(x=>x.team==="A").length,5);
 assert.equal(roster.filter(x=>x.team==="B").length,5);
 const extra=await client({...join,name:"Z"});assert.equal((await extra.get("error")).reason,"full");
 a.send({op:"start"});while(!(await a.get("roster")).started){}
 assert.deepEqual(await list(),[]);
 ps[1].send({op:"input",input:[1,2,3,4]});assert.equal((await a.get("input")).id,2);
 const rows=roster.map(p=>[p.id,2,3,4,5,6]);a.send({op:"state",rows});
 for(const p of ps.slice(1))assert.deepEqual((await p.get("state")).rows,rows);
 const b=await client({op:"create",title:"Room B",name:"B",password:"secret"});await b.get("joined");
 const [two]=await list();assert.equal(two.locked,true);assert(!JSON.stringify(two).includes("secret"));
 extra.send({op:"join",name:"Z",code:two.code});assert.equal((await extra.get("error")).reason,"denied");
 b.w.close();a.w.close();extra.w.close();await sleep(400);assert.deepEqual(await list(),[]);
 // ---- 확장 기능: 게임 자료 전달, 끊김 유지, 재접속, 다시 대기실, 내보내기
 const rec=(to,s)=>{const b=Buffer.from(s),h=Buffer.alloc(5);h[0]=to;h.writeInt32LE(b.length,1);return Buffer.concat([h,b])};
 const h=await client({op:"create",title:"Room K",name:"H",keep:true,token:"th"});await h.get("joined");
 const [kr]=await list();
 const c2=await client({op:"join",code:kr.code,name:"C2",token:"t2"});assert.equal((await c2.get("joined")).id,2);
 const c3=await client({op:"join",code:kr.code,name:"C3",token:"t3"});assert.equal((await c3.get("joined")).id,3);
 h.w.send(Buffer.concat([rec(2,"to2"),rec(3,"to3"),rec(9,"none"),rec(1,"self")]));
 let g=(await c2.get("bin")).data;assert.equal(g[0],1);assert.equal(g.subarray(1).toString(),"to2");
 g=(await c3.get("bin")).data;assert.equal(g.subarray(1).toString(),"to3");
 c2.w.send(rec(3,"hi"));g=(await h.get("bin")).data;assert.equal(g[0],2);assert.equal(g.subarray(1).toString(),"hi");
 await sleep(50);await assert.rejects(c3.get("bin")); // 참가자끼리는 직접 보낼 수 없다
 h.w.send(rec(2,"x".repeat(60000)));assert.equal((await c2.get("bin")).data.length,60001);
 h.send({op:"start"});while(!(await h.get("roster")).started){}
 c2.w.close();while((await h.get("roster")).roster.length!==2){}
 assert.equal(c3.w.closed,false);
 const bad=await client({op:"rejoin",code:kr.code,name:"C2",token:"zz"});assert.equal((await bad.get("error")).reason,"gone");
 const late=await client({op:"join",code:kr.code,name:"L"});assert.equal((await late.get("error")).reason,"started");
 const back=await client({op:"rejoin",code:kr.code,name:"C2",token:"t2"});assert.equal((await back.get("joined")).id,2);
 const twice=await client({op:"rejoin",code:kr.code,name:"C2",token:"t2"});assert.equal((await twice.get("joined")).id,2);
 await sleep(200);assert.equal(back.w.closed,true);
 h.w.send(rec(2,"again"));assert.equal((await twice.get("bin")).data.subarray(1).toString(),"again");
 h.send({op:"reopen"});await sleep(150);assert.equal((await list()).length,1);
 h.send({op:"kick",id:3});await sleep(200);assert.equal(c3.w.closed,true);assert.equal((await list())[0].players,2);
 c3.w.close();h.w.close();await sleep(300);assert.equal(twice.w.closed,true);assert.deepEqual(await list(),[]);
 for(const x of [bad,late])x.w.close();
 console.log("PASS relay data, 60KB, keep, rejoin, reopen, kick");
 console.log("PASS discovery, 5v5, full, start, input, 9 snapshots, password, cleanup");
})().catch(e=>{console.error(e);process.exitCode=1}).finally(()=>proc.kill());

