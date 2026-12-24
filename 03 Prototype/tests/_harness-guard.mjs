// Guards for test suites that install fake browser globals (the React harness): a failed bundle import must not leave them behind,
// and a test that never settles must fail by name instead of hanging its shard.
const KEYS=['document','window','IS_REACT_ACT_ENVIRONMENT','MessageChannel'];

/** Runs `load` (the import of a bundle that installs the fake globals); when it throws, the globals are put back as they were. */
export async function loadKeepingGlobals(load){
  const before=KEYS.map(k=>[k,k in globalThis,globalThis[k]]);
  try{return await load();}
  catch(e){for(const [k,had,v] of before){if(had)globalThis[k]=v;else delete globalThis[k];}throw e;}
}

/** The limit of one harness test. Far above a normal run (milliseconds each), so only a test that really hangs reaches it. */
export const TEST_LIMIT_MS=120000;

/** `work`, or a failure that names the test after `ms`. Cannot interrupt a synchronous endless loop. */
export function withTimeLimit(name,work,ms=TEST_LIMIT_MS){
  let timer;
  const limit=new Promise((_,reject)=>{timer=setTimeout(()=>reject(new Error(`${name}: still running after ${ms/1000} s, the test hangs`)),ms);});
  return Promise.race([work,limit]).finally(()=>clearTimeout(timer));
}
