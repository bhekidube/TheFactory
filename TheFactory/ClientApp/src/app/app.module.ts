import { BrowserModule } from '@angular/platform-browser';
import { APP_INITIALIZER, NgModule } from '@angular/core';
import { LottieModule } from 'ngx-lottie';
import player from 'lottie-web';
export function playerFactory() {
  return player;
}
import { FormsModule } from '@angular/forms';
import { HttpClientModule } from '@angular/common/http';
import { RouterModule } from '@angular/router';
import { MatTableModule } from '@angular/material/table';
import { MatPaginatorModule } from '@angular/material/paginator';
import { MatSortModule } from '@angular/material/sort';
import { ScrollingModule } from '@angular/cdk/scrolling';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';

import { AppComponent } from './app.component';
import { MascotAvatarComponent } from './bus-search/mascot-avatar.component';
import { NavMenuComponent } from './nav-menu/nav-menu.component';
import { HomeComponent } from './home/home.component';
import { CounterComponent } from './counter/counter.component';
import { FetchDataComponent } from './fetch-data/fetch-data.component';
import { BusSearchComponent } from './bus-search/bus-search.component';
import { ZimraDeclarationComponent } from './zimra-declaration/zimra-declaration.component';
import { ZimraComponent } from './zimra/zimra.component';
import { FaresComponent } from './fares/fares.component';
import { DutyCalculatorComponent } from './dutycalculator/dutycalculator.component';
import { OperatorRouteComponent } from './operator-route/operator-route.component';
import { AdminScreenComponent } from './admin-screen/admin-screen.component';
import { AllUsersDirectoryComponent } from './admin-screen/all-users-directory.component';
import { AuthComponent } from './auth/auth.component';
import { ForgotPasswordComponent } from './forgot-password/forgot-password.component';
import { ResetPasswordComponent } from './reset-password/reset-password.component';
import { AppRoutingModule } from './app-routing.module';
import { OperatorAdminComponent } from './operator-admin/operator-admin.component';
import { LogoutLinkComponent } from './logout-link/logout-link.component';
import { OperatorRouteTripComponent } from './operator-route-trip/operator-route-trip.component';
import { BrowserAnimationsModule } from '@angular/platform-browser/animations';
import { LearnerManagementComponent } from './learner-management/learner-management.component';
import { LearningComponent } from './learning/learning.component';
import { LearningSchoolComponent } from './learning/learning-school.component';
import { ClassDetailComponent } from './class-detail/class-detail.component';
import { CurriculumViewComponent } from './curriculum-view/curriculum-view.component';
import { LearnerDetailComponent } from './learner-detail/learner-detail.component';
import { WorkManagementComponent } from './work-management/work-management.component';
import { WorkDetailComponent } from './work-detail/work-detail.component';
import { StaffManagementComponent } from './staff-management/staff-management.component';
import { FinanceDashboardComponent } from './finance-dashboard/finance-dashboard.component';
import { DocumentsComponent } from './documents/documents.component';
import { TableSortPipe } from './table-sorting';
import { AuthService } from './services/auth.service';

export function initializeDevelopmentRole(authService: AuthService): () => void {
  return () => authService.applyDevelopmentRoleOverride();
}

@NgModule({
  declarations: [
    AppComponent,
    NavMenuComponent,
    HomeComponent,
    CounterComponent,
    FetchDataComponent,
    BusSearchComponent,
    MascotAvatarComponent,
    ZimraDeclarationComponent,
    OperatorRouteComponent,
    AdminScreenComponent,
    AllUsersDirectoryComponent,
    AuthComponent,
    ForgotPasswordComponent,
    ResetPasswordComponent,
    OperatorAdminComponent,
    LogoutLinkComponent,
    OperatorRouteTripComponent,
    ZimraComponent,
    FaresComponent,
    DutyCalculatorComponent,
    LearnerManagementComponent,
    LearningComponent,
    LearningSchoolComponent,
    ClassDetailComponent,
    CurriculumViewComponent,
    LearnerDetailComponent,
    WorkManagementComponent,
    WorkDetailComponent,
    StaffManagementComponent,
    FinanceDashboardComponent,
    DocumentsComponent,
    TableSortPipe
  ],
  imports: [
    BrowserModule.withServerTransition({ appId: 'ng-cli-universal' }),
    HttpClientModule,
    FormsModule,
    AppRoutingModule,
    RouterModule.forRoot([
      { path: '', component: HomeComponent, pathMatch: 'full' },
      { path: 'counter', component: CounterComponent },
      { path: 'fetch-data', component: FetchDataComponent },
    ]),
    BrowserAnimationsModule,
    MatTableModule,
    MatPaginatorModule,
    MatSortModule,
    ScrollingModule,
    MatFormFieldModule,
    MatInputModule,
    MatCheckboxModule,
    MatIconModule,
    LottieModule.forRoot({ player: playerFactory })
  ],
  providers: [{
    provide: APP_INITIALIZER,
    useFactory: initializeDevelopmentRole,
    deps: [AuthService],
    multi: true
  }],
  bootstrap: [AppComponent]
})
export class AppModule { }
