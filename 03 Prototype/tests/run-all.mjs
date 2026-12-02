// `npm test`: runs tests/run.mjs in HCC_TEST_SHARDS separate node processes (default 4), one after another, and merges their evidence
// into evidence/domain-tests.json with one summary line, so the gate reads it exactly as before.
// Why (SF2A, 2 Dec 2026): the suites keep their FY26 states alive at module level, so one process for all 300+ suite files reached the
// 8 GB heap limit, and Node 25 on Windows then ends WITHOUT any message (exit 1, no summary, no FAIL line). A shard that ends that way,
// or writes no evidence, fails the whole run here and is named.
// HCC_TEST_ONLY=<regex> (dev loop) still runs in one process, as before. HCC_TEST_SHARDS=1 gives the old single-process run.
import {spawnSync} from 'node:child_process';
import {readFileSync,writeFileSync,rmSync,existsSync,mkdirSync} from 'node:fs';
const n=process.env.HCC_TEST_ONLY?1:Math.max(1,Number(process.env.HCC_TEST_SHARDS??4)|0);
const node=process.execPath,args=['--max-old-space-size=8192','tests/run.mjs'];
if(n===1){const r=spawnSync(node,args,{stdio:'inherit',env:{...process.env,HCC_TEST_SHARD:''}});process.exit(r.status??1);}
mkdirSync('evidence',{recursive:true});
const shardFile=i=>`evidence/domain-tests.shard-${i}.json`;
for(let i=1;i<=n;i++)rmSync(shardFile(i),{force:true});
const merged={runAt:new Date().toISOString(),passed:0,failed:0,total:0,asyncTests:0,shards:n,results:[]};
const broken=[];
for(let i=1;i<=n;i++){
  console.log(`== shard ${i}/${n}`);
  const r=spawnSync(node,args,{stdio:'inherit',env:{...process.env,HCC_TEST_SHARD:`${i}/${n}`}});
  let j=null;
  if(existsSync(shardFile(i)))try{j=JSON.parse(readFileSync(shardFile(i),'utf8'));}catch{j=null;}
  if(!j){broken.push(`shard ${i}/${n} ended without a result (exit ${r.status??r.signal})`);continue;}
  merged.passed+=j.passed;merged.failed+=j.failed;merged.total+=j.total;merged.asyncTests+=j.asyncTests;merged.results.push(...j.results);
  if(r.status!==0&&j.failed===0)broken.push(`shard ${i}/${n} exit ${r.status??r.signal} with no failed test recorded`);
  rmSync(shardFile(i),{force:true});
}
for(const b of broken){console.error('FAIL [runner] '+b);merged.results.push({name:'[runner] '+b,status:'failed',error:b});merged.failed++;merged.total++;}
writeFileSync('evidence/domain-tests.json',JSON.stringify(merged,null,2));
console.log(`${merged.passed}/${merged.total} tests passed (${merged.asyncTests} async) in ${n} processes`);
process.exit(merged.failed===0?0:1);
