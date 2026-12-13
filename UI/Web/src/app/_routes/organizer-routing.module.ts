import {Routes} from "@angular/router";
import {ImportComponent} from "../organizer/import/import.component";
import {adminGuard} from "../_guards/admin.guard";

// Kavita-mod: library organizer
export const routes: Routes = [
  {path: '', component: ImportComponent, pathMatch: 'full', title: 'title.import', canActivate: [adminGuard]},
];
