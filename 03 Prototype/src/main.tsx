// Entry point. See app/App.tsx for the shell and services/mock for the prototype mock service.
import React from 'react';
import {createRoot} from 'react-dom/client';
import {App} from './app/App';
import {installA11yEnhancer} from './components/ui';
import {keepFocusVisible} from './app/keyboardFocus'; // FIX9 D31-5
import {SurveyEntry} from './features/services/SurveyEntry'; // SF3-C2 qrsurvey: the login-free guest page
// Wave TRN training driver: prototype build with ?training=1 only; the define makes this branch (and the driver) vanish from the production bundle.
if(process.env.HCC_BUILD!=='production'&&new URLSearchParams(location.search).has('training'))void import('./app/demo/training');
// SF3-C2 qrsurvey: an address ending in '#/survey/<token>' (the room card's QR code) opens the guest survey page INSTEAD of the app: no sign-in, no staff screen, no hotel data.
createRoot(document.getElementById('root')!).render(SurveyEntry.matches(location.hash)?<SurveyEntry hash={location.hash}/>:<App/>);
installA11yEnhancer();
keepFocusVisible();
