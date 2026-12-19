// SF3-C2 qrsurvey: chooses the adapter of the guest survey page for this build and mounts it. Kept apart from QrSurvey.tsx so main.tsx imports little.
import React,{useMemo} from 'react';
import {GuestSurveyPage,serverSurveyApi,demoSurveyApi,surveyTokenFromHash} from './QrSurvey';
import {loadStored,saveStored} from '../../app/storage';
import {execute} from '../../services/mock';

export function SurveyEntry({hash}:{hash:string}){
  const token=surveyTokenFromHash(hash)??'';
  const api=useMemo(()=>process.env.HCC_BUILD==='production'?serverSurveyApi()
    :demoSurveyApi({load:()=>loadStored(),save:saveStored,execute:execute as never,uid:'owner'}),[]);
  return <GuestSurveyPage token={token} api={api}/>;
}
SurveyEntry.matches=(hash:string)=>surveyTokenFromHash(hash)!==undefined;
