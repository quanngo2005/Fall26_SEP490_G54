import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    title: 'Chi nhánh',
    loadComponent: () =>
      import('./department-list.component').then((m) => m.DepartmentListComponent),
  },
];
