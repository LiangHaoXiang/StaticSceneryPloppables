// 离线回归测试：不启动游戏，直接驱动真实的 optional-ail-icons.ts（见同目录上一级的 src/mods/）。
//
// 思路：游戏界面没法在命令行里跑，所以这里搭一个「假环境」——
//   - 假时钟：setTimeout 不真的等待，由 tick(ms) 手动推进，几千毫秒的等待瞬间跑完；
//   - 假 React：只实现 hook 真正用到的 useState / useRef / useEffect，按调用顺序保存状态；
//   - 假图片：createElement('img') 返回一个设置 src 后自动「加载成功」的对象，并记录加载时刻；
//   - 假引擎：window.engine，收到查询请求后回一个带流水号的图标地址。
// 然后把源码转译成 CommonJS，放进 vm 沙箱里执行，拿到真正的 hook 来跑。
//
// 下面三组断言分别对应三个已经修掉的真实 bug，改动图标模块后务必跑一遍（ssp-ui 目录下 npm test）：
//   A. 重开面板 / 切换存档不能重复加载同一张图；缓存必须按原版建筑名而不是目录下标；
//   B. 同一个目录下标换成了别的建筑，不能继承上一栋的图；
//   C. 面板开很久之后再改筛选，新露出的条目仍然要能加载图标。
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const ts = require('typescript');
const source = fs.readFileSync(path.join(__dirname, '../src/mods/optional-ail-icons.ts'), 'utf8');
let clock = 10000, timers = [], nextTimer = 1, requests = [], images = [], handlers = new Map(), current;
// ---- 假时钟：setTimer 只登记「何时到期该做什么」，真正推进时间靠下面的 tick() ----
const setTimer = (fn, ms) => { const id = nextTimer++; timers.push({ id, at: clock + ms, fn }); return id; };
const clearTimer = id => { timers = timers.filter(t => t.id !== id); };
function tick(ms) {
  const end = clock + ms;
  for (;;) {
    timers.sort((a,b) => a.at - b.at);
    if (!timers.length || timers[0].at > end) break;
    const t = timers.shift(); clock = t.at; t.fn();
  }
  clock = end;
}
// ---- 假引擎：只响应图标查询，1ms 后回一个 coui://ail/ 地址（下标 i、流水号 s 原样带回）----
const engine = { on(k,fn) { handlers.set(k,fn); }, off(k,fn) { if(handlers.get(k) === fn) handlers.delete(k); }, trigger(k,payload) {
  if(k !== 'ssp.requestOptionalIcon') return;
  requests.push({ at: clock, payload });
  const [i,s] = String(payload).split(':').map(Number);
  setTimer(() => handlers.get('ssp.optionalIconResult.update')?.(JSON.stringify({ i,s,url:`coui://ail/BuildingPrefab.${current.name(i)}.png` })),1);
}};
// ---- 假 React：按下标顺序保存每个 hook 的状态，模拟「同一次挂载内多次渲染状态延续」----
const React = { useState(initial) { const i=current.cursor++; if(!(i in current.states)) current.states[i]=initial; return [current.states[i], fn=>{current.states[i]=typeof fn==='function'?fn(current.states[i]):fn;current.dirty=true;}]; }, useRef(initial) { const i=current.cursor++; if(!(i in current.states)) current.states[i]={current:initial}; return current.states[i]; }, useEffect(fn,deps) { const i=current.cursor++; const prior=current.effects[i]; if(!prior || deps.some((x,j)=>x!==prior.deps[j])) {prior?.cleanup?.(); current.effects[i]={deps, cleanup:fn()};} } };
// ---- 沙箱：把源码需要的全局都换成上面的假对象（图片设置 src 后 1ms 自动 onload）----
const sandbox = {module:{exports:{}}, exports:{}, require(k){ if(k==='react')return {__esModule:true,default:React}; throw Error(k); }, window:{engine}, document:{createElement(){const image={onload:null,onerror:null,set src(value){ this._src=value; images.push({at:clock,url:value});setTimer(()=>this.onload?.(),1); }};return image;}}, setTimeout:setTimer, clearTimeout:clearTimer, Date:{now:()=>clock}, console};
sandbox.exports=sandbox.module.exports;
vm.runInNewContext(ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.CommonJS,target:ts.ScriptTarget.ES2020,esModuleInterop:true}}).outputText,sandbox,{filename:'optional-ail-icons.js'});
const hook=sandbox.module.exports.useOptionalAilIcons;
// ---- 三个小工具：模拟「挂载一个面板」「渲染一次（传入可见/缓冲下标）」「卸载面板」----
function mount(names) { const app={states:[],effects:[],cursor:0,dirty:false,names, name(i){return this.names[i]}}; current=app;return app; }
function render(app,visible,buffer=[]) {current=app;app.cursor=0;return hook(visible.map(i=>({i,key:app.name(i)})),buffer.map(i=>({i,key:app.name(i)})));}
function unmount(app){ for(const e of app.effects) e?.cleanup?.(); }

// ---- A. 首屏出图、重开面板与切存档不重复加载，缓存按原版建筑名 ----
const a=mount(['EU_L1','NA_L1']);render(a,[0,1]);tick(500);
assert.equal(images.length,2,'both visible AIL pictures must load');
assert.ok(images[1].at-images[0].at <= 100,'visible images should load at roughly half the old interval');
const firstCount=images.length;unmount(a);
// 关掉面板再打开：应当直接命中缓存，不再发起任何图片加载
const b=mount(['EU_L1','NA_L1']);let cached=render(b,[0]);tick(500);
assert.equal(cached.get(0),'coui://ail/BuildingPrefab.EU_L1.png','reopened panel shows cached original image');
assert.equal(images.length,firstCount,'reopen must not load the same AIL picture again');unmount(b);
// 切存档后目录顺序颠倒：同一栋建筑换了下标，仍然要认出它是同一张图
const c=mount(['NA_L1','EU_L1']);cached=render(c,[1]);tick(500);
assert.equal(cached.get(1),'coui://ail/BuildingPrefab.EU_L1.png','same source prefab survives save reorder');
assert.equal(images.length,firstCount,'switching saves should reuse an identical original building image');
render(c,[0]);tick(500);
assert.equal(images.length,firstCount,'the other original building should also reuse its image');

// ---- B. 下标被复用但换了建筑：不能把上一栋的图错贴到这一栋上 ----
c.names[0]='FILTER_NEW';render(c,[0]);tick(500);
assert.equal(images.length,firstCount+1,'different building at a reused index must not inherit another image');

// ---- C. 面板开着放了很久（91 秒）之后才换筛选：新露出的条目仍要出图 ----
tick(91000); // panel c has remained mounted
c.names[0]='FILTER_AFTER_WAIT';render(c,[0]);tick(500);
assert.equal(images.length,firstCount+2,'newly visible filtered item must load even after panel has been open >90s');
assert.ok(images[firstCount+1].at - requests.at(-1)?.at < 1000,'new image should start promptly');
unmount(c);
console.log('optional AIL cache / save reorder / long-open filter replay passed');
