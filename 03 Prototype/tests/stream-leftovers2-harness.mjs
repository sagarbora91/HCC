// LEFTOVERS2 · tn2-AUDIT finding 7: the guards of the React component harness (tests/_harness-guard.mjs).
import {loadKeepingGlobals,withTimeLimit,TEST_LIMIT_MS} from './_harness-guard.mjs';
export function register({test,assert}){
  const T='[LEFTOVERS2-HARNESS] ';
  test(T+'a bundle import that throws after installing the fake globals leaves none behind',async()=>{
    const before={doc:'document' in globalThis,win:'window' in globalThis,act:globalThis.IS_REACT_ACT_ENVIRONMENT,channel:globalThis.MessageChannel};
    await assert.rejects(()=>loadKeepingGlobals(async()=>{
      globalThis.document={fake:true};globalThis.window={fake:true};globalThis.IS_REACT_ACT_ENVIRONMENT=true;globalThis.MessageChannel=class{};
      throw new Error('component module failed to load');
    }),/failed to load/);
    assert.deepEqual({doc:'document' in globalThis,win:'window' in globalThis,act:globalThis.IS_REACT_ACT_ENVIRONMENT,channel:globalThis.MessageChannel},before);
  });
  test(T+'a test that never settles fails by name at the limit; one that settles is untouched',async()=>{
    await assert.rejects(()=>withTimeLimit('[X] stuck test',new Promise(()=>{}),20),/\[X\] stuck test: still running after 0\.02 s/);
    assert.equal(await withTimeLimit('[X] quick',Promise.resolve(7),20),7);
    assert.ok(TEST_LIMIT_MS>=60000,'generous: a slow PC must not trip it');
  });
}
