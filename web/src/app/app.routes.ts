import { Routes } from '@angular/router';
import { Shell } from './layout/shell';
import { ChatPage } from './pages/chat';
import { DocumentsPage } from './pages/documents';
import { InsightsPage } from './pages/insights';

export const routes: Routes = [
  {
    path: '',
    component: Shell,
    children: [
      { path: '', component: ChatPage },
      { path: 'c/:id', component: ChatPage },
      { path: 'documents', component: DocumentsPage },
      { path: 'insights', component: InsightsPage },
    ],
  },
  { path: '**', redirectTo: '' },
];
