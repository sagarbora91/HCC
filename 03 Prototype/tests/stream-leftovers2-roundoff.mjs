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
}
