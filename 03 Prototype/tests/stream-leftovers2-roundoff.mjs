// LEFTOVERS2 · audit note 1 (DEC-332): the paper bill's round-off line is in no column of the room-wise revenue report, as on the server.
// Fictional data. Money is integer paise.
export function register({test,M,assert}){
  const {seed}=M;
  const T='[LEFTOVERS2-ROUNDOFF] ';
  const RW='rpt.rooms.room-wise-revenue';

  test(T+'room-wise revenue leaves the paper round-off lines out of "other room charges" and of the total; the column sums still agree',()=>{
    const s=structuredClone(seed());
    const run=st=>M.runReport(st,'owner',RW,{from:st.date,to:st.date},{all:true});
    const before=run(s);
    const b=s.bookings.find(x=>x.status==='In house');
    const line=(id,amount,extra)=>({id,label:'Round-off · paper invoice DEMO/2627/M0012',amount,date:s.date,kind:'adjustment',taxBps:0,...extra});
    b.lines.push(line('ro-down',-40,{roundOff:true}),line('ro-up',30,{roundOff:true}));
    assert.deepEqual(run(s).rows,before.rows);
    // the same words without the mark are an ordinary correction and stay in the report
    b.lines.push(line('typed',-40));
    const after=run(s).rows,total=after.at(-1).cells;
    assert.equal(total.other,(before.rows.at(-1)?.cells.other??0)-40);
    for(const k of ['tariff','extra','other','total'])assert.equal(total[k],after.filter(x=>x.kind==='row').reduce((a,x)=>a+x.cells[k],0),k);
    assert.equal(total.total,total.tariff+total.extra+total.other);
  });

  test(T+'the paper round-off is no extra charge of the guest tariff, no allowance or void and no cancelled line; a typed line still is',()=>{
    const s=structuredClone(seed());
    const b=s.bookings.find(x=>x.status==='In house');
    const run=(id,params)=>M.runReport(s,'owner',id,params,{all:true}).rows;
    const d={from:s.date,to:s.date};
    const reports=()=>[run('rpt.guests.guest-tariff',{party:b.guest,from:b.arrival,to:b.arrival}),run('rpt.money.allowances-voids',d),run('rpt.admin.cancelled-lines',d)];
    const before=reports();
    const line=(id,amount,extra)=>({id,label:'Round-off · paper invoice DEMO/2627/M0012',amount,date:s.date,kind:'adjustment',taxBps:0,...extra});
    // the entry's line, then its reversal when the entry is rejected
    b.lines.push(line('ro',-40,{roundOff:true}),line('ro-rev',40,{roundOff:true,reversalOf:'ro'}));
    assert.deepEqual(reports(),before);
    // without the mark the same pair is seen by all three
    b.lines.push(line('typed',-40),line('typed-rev',30,{reversalOf:'typed'}));
    const after=reports();
    for(const i of [0,1,2])assert.notDeepEqual(after[i],before[i],'report '+i);
  });
}
