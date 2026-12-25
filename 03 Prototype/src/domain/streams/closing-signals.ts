// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026) · the two signals that join the open POS checks as overridable day-close blockers:
// key cards still live on rooms of guests who left today, and the backup. Pure; twin of the server's SqlNightAuditSignals + CloseOverrideRules.BackupState.
// (They lived in night-audit.ts, which imports closing.ts; closingPreflight needs them, so they sit here with no import of closing.ts.)
import type {State,Booking} from '../types';
import {isProductionBuild} from '../build';
import {keyActiveCards,keyWrongCards} from './keys';
import {sysHealthView} from './syshealth';

/** Departed today (or still marked checked-out on the business date) with a card that is still active, manual, or wrongly written and not cancelled. */
export function naDepartedWithKeys(s:State):Booking[]{
  return s.bookings.filter(b=>b.status==='Departed'&&b.departure===s.date&&(keyActiveCards(s,b.id).length>0||keyWrongCards(s,b.id).length>0));
}

export type NABackup={ok:boolean;at?:string;/** the latest run failed after the last good one (or no good one exists) */failed:boolean;/** false = this client cannot see the backup record (server mode without the System health slice): not checked, never blocks here */known:boolean;detail:string};
/** A successful backup taken on the business date. Demo: the simulated backup history (Backup & recovery page; nightly run after 02:00, "Run backup now"
 *  adds a manual one). Server: System health's last good backup / last run (Owner, Tech admin). No backup recorded at all = not configured: it blocks
 *  (override available, QWQ-1 default). A failed latest run blocks as well. Same threshold as the line always used: a good backup on the business date. */
export function naBackupToday(s:State):NABackup{
  if(isProductionBuild()&&!s.sysHealthX)return {ok:true,failed:false,known:false,detail:'Not checked here: the server decides'};
  // A value stored on the slice wins (server answer, or a test / import); otherwise the demo's simulated history (sysHealthView).
  const h=s.sysHealthX,v=sysHealthView(s),last=h?.lastBackup??v.lastBackup;
  const at=h?.lastOkBackupAt??v.lastOkBackupAt??(last?.ok?last.at:undefined);
  const failed=!!last&&!last.ok&&(!at||last.at>=at);
  const ok=!!at&&at.slice(0,10)>=s.date&&!failed; // on the business date or later (a close after midnight still sees the next day's 02:00 run)
  const when=at?at.replace('T',' '):'';
  const detail=ok?`Backup at ${at!.slice(11,16)||at}`:!at?(failed?'The last backup run failed; no good backup recorded':'No backup recorded'):failed?`The last backup run failed · last good backup ${when}`:`Last good backup ${when}`;
  return {ok,at,failed,known:true,detail};
}
