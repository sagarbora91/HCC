// PAP lane 6 — UI registration: page 'paper' (nav under FRONT DESK, desktop and phone share the responsive component). Merged by app/registry.ts.
import {FileText} from 'lucide-react';
import type {FeatureRegistration} from '../../app/registry';
import {PaperPage} from './PaperPage';

export const registration:FeatureRegistration={
  pages:{paper:PaperPage},
  nav:[{group:'FRONT DESK',item:{id:'paper',label:'Paper re-entry',icon:FileText,p:['checkout','approve']},after:'keys'}],
  mobile:{pages:{paper:PaperPage}},
};
