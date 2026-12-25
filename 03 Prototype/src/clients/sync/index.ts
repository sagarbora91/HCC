// Sync layer surface for tests (tests/_sync-harness.mjs bundles this file for Node). The app imports ./react.tsx.
export * from './types';
export * from './map';
export * from './capabilities';
export * from './auth';
export * from './apk';
export * from './credentials';
export * from './cache';
export * from './empty';
export * from './runtime';
export * from './registry';
export {core} from './core';
export {cashBlockedReason,shiftClosedText,CASH_NEEDS_OWN_SHIFT} from './money';
export {GRP_BLOCKS_REFUSAL,grpBlocksOnServer,grpSetBlocksOnServer} from '../../domain/streams/groups'; // DEC-080 group-block switch (tests flip it)
export {cashTransferFromServer,cashDeskFromServer} from './cashier'; // Wave B1 (DEC-073 / DEC-078)
export {signInText,errorText,HccClientError} from '../errors';
export {reservations,bookingFromServer} from './reservations';
export * from './guestid';
export * from './payfiles';
export {staffFromServer} from './staff';
export {createHttpTransport,dispositionFileName} from '../http';
export {loadServerReport,loadServerHistory,closingFromDailyView,todayFigures,fyMonths,REPORT_MAX_DAYS,SERVER_DETAIL_NOTE} from './reports';
export * from './reads';
export {defFromServer as hubDefFromServer,resultFromServer as hubResultFromServer,exportLogFromServer as hubExportLogFromServer,mergeHubDefs,base64Bytes,
  loadHubCatalogue,runHubReport,loadHubExportLog,exportHubFile,NOT_ON_SERVER} from './reports-hub-run'; // AF2-HUB-SERVER
export {MST_SERVER} from './masters';
export {orderFromServer} from './pos';
export {gstr1FromServer,loadServerGstr1} from './gstr1';
export * from './accounting-reports'; // ACC-2 acc2-parity: report readers for any range (contract §8)
export {keyRegisterNext} from './keys';
export {createKeyPoller,KEY_POLL_TICK_MS,KEY_POLL_IDLE_MS,KEY_POLL_UNATTENDED_MS} from './keyPoll';
export {keyActiveCards,keyWrongCards,keyCounts,keyExtraBase,keyPanelNotice} from '../../domain/streams/keys';
