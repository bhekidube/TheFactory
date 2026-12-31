import { Injectable } from '@angular/core';
import { HttpClient, HttpHeaders, HttpResponse } from '@angular/common/http';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  AttendanceSessionDto,
  ClassAssignedSubjectDto,
  ClassDetailDto,
  ClassDto,
  AllUsersDirectoryDto,
  CreateClassRequestDto,
  CreateLearnerRequestDto,
  GradeDto,
  StaffDto,
  StaffDocumentDto,
  StaffUpsertRequest,
  UpdateClassRequestDto,
  LearnerLookupDto,
  LearnerDto,
  LearnerDocumentDto,
  LearnerDetailDto,
  LearnerAcademicRecordDto,
  LearnerReportPreviewDto,
  LearnerReportResponseDto,
  InitiateAttendanceRequestDto,
  SaveAttendanceRequestDto,
  SubjectUpsertRequestDto,
  TeacherLookupDto,
  SubjectDto,
  WorkDto,
  WorkDetailDto,
  WorkLearnerMarkDto,
  SaveWorkMarksRequestDto,
  WorkUpsertRequestDto,
  WorkTypeLookupDto,
  TermAssessmentReportItemDto,
  SubjectScoreDto,
  SubjectScoreUpsertRequest
} from '../learner-management/learner-management.models';

export interface UserRoleDto {
  userRoleId: number;
  name: string;
}

export interface CreateSchoolRequest {
  name: string;
  logoUrl?: string;
}

export interface AssignUserRoleRequest {
  userId: number;
  userRoleId: number;
}

export interface UserLookupDto {
  userId: number;
  name: string;
  email: string;
}

export interface ActiveClassCountDto {
  totalClasses: number;
}

@Injectable({
  providedIn: 'root'
})
export class LearnerManagementService {
  private readonly baseUrl = `${environment.apiBaseUrl}/api`;

  constructor(private readonly http: HttpClient) {}

  getSchools(): Observable<Array<{ id: number; name: string }>> {
    return this.http.get<Array<{ id: number; name: string }>>(`${this.baseUrl}/schools`);
  }

  createSchool(payload: CreateSchoolRequest): Observable<{ id: number; name: string }> {
    return this.http.post<{ id: number; name: string }>(`${this.baseUrl}/schools`, payload, this.getAdminRequestOptions());
  }

  getUserRoles(): Observable<UserRoleDto[]> {
    return this.http.get<UserRoleDto[]>(`${this.baseUrl}/userroles`, this.getAdminRequestOptions());
  }

  searchUsers(query: string): Observable<UserLookupDto[]> {
    return this.http.get<UserLookupDto[]>(
      `${this.baseUrl}/userroles/users?query=${encodeURIComponent(query)}`,
      this.getAdminRequestOptions()
    );
  }

  assignUserRole(payload: AssignUserRoleRequest): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.baseUrl}/userroles/assign`, payload, this.getAdminRequestOptions());
  }

  getAllUsersDirectory(): Observable<AllUsersDirectoryDto[]> {
    return this.http.get<AllUsersDirectoryDto[]>(`${this.baseUrl}/admin/users`, this.getAdminRequestOptions());
  }

  deleteDirectoryUser(userId: number, reassignUserId: number): Observable<{ message: string }> {
    return this.http.delete<{ message: string }>(
      `${this.baseUrl}/admin/users/${userId}?reassignUserId=${reassignUserId}`,
      this.getAdminRequestOptions()
    );
  }

  setSelectedTenantId(tenantId: number): void {
    localStorage.setItem('selectedTenantId', tenantId.toString());
  }

  clearSelectedTenantId(): void {
    localStorage.removeItem('selectedTenantId');
  }

  getLearners(): Observable<LearnerDto[]> {
    return this.http.get<LearnerDto[]>(`${this.baseUrl}/learners`, this.getRequestOptions());
  }

  getClasses(year?: number, includeHistoric = false): Observable<ClassDto[]> {
    const query = includeHistoric ? '?includeHistoric=true' : year ? `?year=${year}` : '';
    return this.http.get<ClassDto[]>(`${this.baseUrl}/classes${query}`, this.getRequestOptions());
  }

  getAvailableClassYears(): Observable<number[]> {
    return this.http.get<number[]>(`${this.baseUrl}/classes/years`, this.getRequestOptions());
  }

  getGrades(): Observable<GradeDto[]> {
    return this.http.get<GradeDto[]>(`${this.baseUrl}/lookup/Grades`, this.getRequestOptions());
  }

  getStaff(schoolId: number, search = ''): Observable<StaffDto[]> {
    const query = search.trim() ? `?search=${encodeURIComponent(search.trim())}` : '';
    return this.http.get<StaffDto[]>(`${this.baseUrl}/schools/${schoolId}/staff${query}`, this.getRequestOptions());
  }

  createStaff(schoolId: number, payload: StaffUpsertRequest): Observable<StaffDto> {
    return this.http.post<StaffDto>(`${this.baseUrl}/schools/${schoolId}/staff`, payload, this.getRequestOptions());
  }

  updateStaff(schoolId: number, nationalId: string, payload: StaffUpsertRequest): Observable<StaffDto> {
    return this.http.put<StaffDto>(`${this.baseUrl}/schools/${schoolId}/staff/${encodeURIComponent(nationalId)}`, payload, this.getRequestOptions());
  }

  updateLegacyStaff(schoolId: number, legacyId: number, payload: StaffUpsertRequest): Observable<StaffDto> {
    return this.http.put<StaffDto>(`${this.baseUrl}/schools/${schoolId}/staff/legacy/${legacyId}`, payload, this.getRequestOptions());
  }

  archiveStaff(schoolId: number, nationalId: string): Observable<void> {
    return this.http.patch<void>(`${this.baseUrl}/schools/${schoolId}/staff/${encodeURIComponent(nationalId)}/archive`, {}, this.getRequestOptions());
  }

  archiveLegacyStaff(schoolId: number, legacyId: number): Observable<void> {
    return this.http.patch<void>(`${this.baseUrl}/schools/${schoolId}/staff/legacy/${legacyId}/archive`, {}, this.getRequestOptions());
  }

  uploadStaffDocument(schoolId: number, staffId: number, formData: FormData): Observable<StaffDocumentDto> {
    return this.http.post<StaffDocumentDto>(
      `${this.baseUrl}/schools/${schoolId}/staff/${staffId}/documents`,
      formData,
      this.getRequestOptions()
    );
  }

  getStaffDocuments(schoolId: number, staffId: number): Observable<StaffDocumentDto[]> {
    return this.http.get<StaffDocumentDto[]>(
      `${this.baseUrl}/schools/${schoolId}/staff/${staffId}/documents`,
      this.getRequestOptions()
    );
  }

  deleteStaffDocument(schoolId: number, staffId: number, documentId: number): Observable<void> {
    return this.http.delete<void>(
      `${this.baseUrl}/schools/${schoolId}/staff/${staffId}/documents/${documentId}`,
      this.getRequestOptions()
    );
  }

  getStaffDocumentDownloadUrl(schoolId: number, staffId: number, documentId: number): string {
    return `${this.baseUrl}/schools/${schoolId}/staff/${staffId}/documents/${documentId}/download`;
  }

  getLearnerDocuments(learnerId: number): Observable<LearnerDocumentDto[]> {
    return this.http.get<LearnerDocumentDto[]>(`${this.baseUrl}/learners/${learnerId}/documents`, this.getRequestOptions());
  }

  uploadLearnerDocument(learnerId: number, formData: FormData): Observable<LearnerDocumentDto> {
    return this.http.post<LearnerDocumentDto>(
      `${this.baseUrl}/learners/${learnerId}/documents`,
      formData,
      this.getRequestOptions()
    );
  }

  deleteLearnerDocument(learnerId: number, documentId: number): Observable<void> {
    return this.http.delete<void>(
      `${this.baseUrl}/learners/${learnerId}/documents/${documentId}`,
      this.getRequestOptions()
    );
  }

  getLearnerDocumentDownloadUrl(learnerId: number, documentId: number): string {
    const tenantId = localStorage.getItem('selectedTenantId');
    const tenantQuery = tenantId ? `?tenantId=${encodeURIComponent(tenantId)}` : '';
    return `${this.baseUrl}/learners/${learnerId}/documents/${documentId}/download${tenantQuery}`;
  }

  getActiveClassCountForSchool(schoolId: number): Observable<ActiveClassCountDto> {
    return this.http.get<ActiveClassCountDto>(
      `${this.baseUrl}/schools/${schoolId}/classes/active-count`,
      this.getRequestOptions()
    );
  }

  createClass(payload: CreateClassRequestDto): Observable<ClassDto> {
    return this.http.post<ClassDto>(`${this.baseUrl}/classes`, payload, this.getRequestOptions());
  }

  updateClass(id: number, payload: UpdateClassRequestDto): Observable<ClassDto> {
    return this.http.put<ClassDto>(`${this.baseUrl}/classes/${id}`, payload, this.getRequestOptions());
  }

  getClassById(id: number): Observable<ClassDetailDto> {
    return this.http.get<ClassDetailDto>(`${this.baseUrl}/classes/${id}`, this.getRequestOptions());
  }

  getAttendanceHistory(classId: number): Observable<string[]> {
    return this.http.get<string[]>(
      `${this.baseUrl}/classes/${classId}/attendance/history`,
      this.getRequestOptions()
    ).pipe(map(dates => dates.map(date => date.slice(0, 10))));
  }

  getAttendanceRegisterForDate(classId: number, date: string): Observable<AttendanceSessionDto> {
    return this.http.get<AttendanceSessionDto>(
      `${this.baseUrl}/classes/${classId}/attendance/by-date?date=${encodeURIComponent(date)}`,
      this.getRequestOptions()
    );
  }

  initiateAttendanceRegister(classId: number, payload: InitiateAttendanceRequestDto): Observable<AttendanceSessionDto> {
    return this.http.post<AttendanceSessionDto>(
      `${this.baseUrl}/classes/${classId}/attendance/initiate`,
      payload,
      this.getRequestOptions()
    );
  }

  saveAttendanceRegister(
    classId: number,
    sessionId: number,
    payload: SaveAttendanceRequestDto
  ): Observable<AttendanceSessionDto> {
    return this.http.post<AttendanceSessionDto>(
      `${this.baseUrl}/classes/${classId}/attendance/${sessionId}/save`,
      payload,
      this.getRequestOptions()
    );
  }

  downloadAttendanceRegisterPdf(classId: number, sessionId: number): Observable<HttpResponse<Blob>> {
    return this.http.get(
      `${this.baseUrl}/classes/${classId}/attendance/${sessionId}/download`,
      {
        observe: 'response',
        responseType: 'blob',
        headers: this.getHeaders()
      }
    );
  }

  searchTeachers(query: string): Observable<TeacherLookupDto[]> {
    return this.http.get<TeacherLookupDto[]>(
      `${this.baseUrl}/teachers/search?q=${encodeURIComponent(query)}`,
      this.getRequestOptions()
    );
  }

  searchLearnersForLookup(query: string): Observable<LearnerLookupDto[]> {
    return this.http.get<LearnerLookupDto[]>(
      `${this.baseUrl}/learners/search?q=${encodeURIComponent(query)}`,
      this.getRequestOptions()
    );
  }

  searchSubjects(query: string): Observable<ClassAssignedSubjectDto[]> {
    return this.http.get<ClassAssignedSubjectDto[]>(
      `${this.baseUrl}/subjects/search?q=${encodeURIComponent(query)}`,
      this.getRequestOptions()
    );
  }

  assignLearnerToClass(classId: number, learnerId: number): Observable<LearnerLookupDto> {
    return this.http.post<LearnerLookupDto>(
      `${this.baseUrl}/classes/${classId}/learners`,
      { learnerId },
      this.getRequestOptions()
    );
  }

  assignSubjectToClass(classId: number, subjectId: number): Observable<ClassAssignedSubjectDto> {
    return this.http.post<ClassAssignedSubjectDto>(
      `${this.baseUrl}/classes/${classId}/subjects`,
      { subjectId },
      this.getRequestOptions()
    );
  }

  getSubjectsForCurriculum(): Observable<SubjectDto[]> {
    return this.http.get<SubjectDto[]>(`${this.baseUrl}/subjects`, this.getRequestOptions());
  }

  createSubject(payload: SubjectUpsertRequestDto): Observable<SubjectDto> {
    return this.http.post<SubjectDto>(`${this.baseUrl}/subjects`, payload, this.getRequestOptions());
  }

  updateSubject(id: number, payload: SubjectUpsertRequestDto): Observable<SubjectDto> {
    return this.http.post<SubjectDto>(`${this.baseUrl}/subjects/${id}`, payload, this.getRequestOptions());
  }

  getWorkItems(): Observable<WorkDto[]> {
    return this.http.get<WorkDto[]>(`${this.baseUrl}/work`, this.getRequestOptions())
      .pipe(map(items => this.normalizeWorkList(items)));
  }

  getWorkTypes(): Observable<WorkTypeLookupDto[]> {
    return this.http.get<WorkTypeLookupDto[]>(`${this.baseUrl}/work-types`, this.getRequestOptions());
  }

  createWorkItem(payload: WorkUpsertRequestDto): Observable<WorkDto> {
    return this.http.post<WorkDto>(`${this.baseUrl}/work`, payload, this.getRequestOptions())
      .pipe(map(item => this.normalizeWorkItem(item)));
  }

  updateWorkItem(id: number, payload: WorkUpsertRequestDto): Observable<WorkDto> {
    return this.http.put<WorkDto>(`${this.baseUrl}/work/${id}`, payload, this.getRequestOptions())
      .pipe(map(item => this.normalizeWorkItem(item)));
  }

  archiveWorkItem(id: number): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/work/${id}`, this.getRequestOptions());
  }

  getClassWorkItems(classId: number): Observable<WorkDto[]> {
    return this.http.get<WorkDto[]>(`${this.baseUrl}/classes/${classId}/work`, this.getRequestOptions())
      .pipe(map(items => this.normalizeWorkList(items)));
  }

  createClassWorkItem(classId: number, payload: WorkUpsertRequestDto): Observable<WorkDto> {
    return this.http.post<WorkDto>(`${this.baseUrl}/classes/${classId}/work`, payload, this.getRequestOptions())
      .pipe(map(item => this.normalizeWorkItem(item)));
  }

  updateClassWorkItem(classId: number, workId: number, payload: WorkUpsertRequestDto): Observable<WorkDto> {
    return this.http.put<WorkDto>(`${this.baseUrl}/classes/${classId}/work/${workId}`, payload, this.getRequestOptions())
      .pipe(map(item => this.normalizeWorkItem(item)));
  }

  archiveClassWorkItem(classId: number, workId: number): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/classes/${classId}/work/${workId}`, this.getRequestOptions());
  }

  getClassWorkDetail(classId: number, workId: number): Observable<WorkDetailDto> {
    return this.http.get<WorkDetailDto>(`${this.baseUrl}/classes/${classId}/work/${workId}`, this.getRequestOptions())
      .pipe(map(detail => this.normalizeWorkDetail(detail)));
  }

  saveClassWorkMarks(classId: number, workId: number, payload: SaveWorkMarksRequestDto): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.baseUrl}/classes/${classId}/work/${workId}/marks`, payload, this.getRequestOptions());
  }

  getLearner(id: number): Observable<LearnerDto> {
    return this.http.get<LearnerDto>(`${this.baseUrl}/learners/${id}`, this.getRequestOptions());
  }

  getLearnerDetail(id: number): Observable<LearnerDetailDto> {
    return this.http.get<LearnerDetailDto>(`${this.baseUrl}/learners/${id}`, this.getRequestOptions());
  }

  getLearnerAcademicRecords(id: number): Observable<LearnerAcademicRecordDto[]> {
    return this.http.get<LearnerAcademicRecordDto[]>(`${this.baseUrl}/learners/${id}/academic-records`, this.getRequestOptions());
  }

  getLearnerReportPreviews(learnerId: number): Observable<LearnerReportPreviewDto[]> {
    return this.http.get<LearnerReportPreviewDto[]>(`${this.baseUrl}/learners/${learnerId}/reports`, this.getRequestOptions());
  }

  getLearnerReportPreviewUrl(learnerId: number, term: string, year: number): string {
    return `${this.baseUrl}/learners/${learnerId}/reports/preview?term=${encodeURIComponent(term)}&year=${year}`;
  }

  downloadLearnerTermReportPdf(learnerId: number, term: string, year: number): Observable<HttpResponse<Blob>> {
    return this.http.get(
      `${this.baseUrl}/learners/${learnerId}/reports/download?term=${encodeURIComponent(term)}&year=${year}`,
      {
        observe: 'response',
        responseType: 'blob',
        headers: this.getHeaders()
      }
    );
  }

  createLearner(payload: CreateLearnerRequestDto): Observable<LearnerDto> {
    return this.http.post<LearnerDto>(`${this.baseUrl}/learners`, payload, this.getRequestOptions());
  }

  updateLearner(id: number, payload: LearnerDto): Observable<LearnerDto> {
    return this.http.put<LearnerDto>(`${this.baseUrl}/learners/${id}`, payload, this.getRequestOptions());
  }

  archiveLearner(id: number): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/learners/${id}`, this.getRequestOptions());
  }

  getReport(learnerId: number): Observable<LearnerReportResponseDto> {
    return this.http.get<LearnerReportResponseDto>(`${this.baseUrl}/reports/${learnerId}`, this.getRequestOptions());
  }

  getTermAssessmentReport(learnerId: number, term: string): Observable<TermAssessmentReportItemDto[]> {
    return this.http.get<TermAssessmentReportItemDto[]>(
      `${this.baseUrl}/reports/${learnerId}/term-assessments?term=${encodeURIComponent(term)}`,
      this.getRequestOptions()
    );
  }

  getSubjects(): Observable<SubjectDto[]> {
    return this.http.get<SubjectDto[]>(`${this.baseUrl}/Lookup/Subjects`, this.getRequestOptions());
  }

  downloadReportPdf(learnerId: number): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.baseUrl}/reports/${learnerId}/pdf`, {
      observe: 'response',
      responseType: 'blob',
      headers: this.getHeaders()
    });
  }

  upsertSubjectScore(learnerId: number, payload: SubjectScoreUpsertRequest): Observable<SubjectScoreDto> {
    return this.http.post<SubjectScoreDto>(`${this.baseUrl}/reports/${learnerId}/scores`, payload, this.getRequestOptions());
  }

  private getRequestOptions(): { headers: HttpHeaders } {
    return { headers: this.getHeaders() };
  }

  private getAdminRequestOptions(): { headers: HttpHeaders } {
    const headers = this.getHeaders()
      .set('X-User-Role', localStorage.getItem('userRole') || '')
      .set('X-User-Id', localStorage.getItem('userId') || '');
    return {
      headers
    };
  }

  private getHeaders(): HttpHeaders {
    const tenantId = localStorage.getItem('selectedTenantId');
    if (!tenantId) {
      return new HttpHeaders();
    }

    return new HttpHeaders({
      'X-Tenant-Id': tenantId
    });
  }

  private normalizeWorkList(items: WorkDto[] | null | undefined): WorkDto[] {
    if (!Array.isArray(items)) {
      return [];
    }

    return items.map(item => this.normalizeWorkItem(item));
  }

  private normalizeWorkItem(item: WorkDto): WorkDto {
    const raw = item as unknown as Record<string, unknown>;
    const totalMarkRaw = raw.totalMark ?? raw.total_mark ?? raw.maxScore ?? 0;
    const totalMark = Number(totalMarkRaw);
    const termRaw = raw.term ?? raw.termOrPeriod ?? '';
    const term = typeof termRaw === 'string' ? termRaw.trim() : String(termRaw ?? '').trim();

    return {
      ...item,
      term,
      totalMark: Number.isFinite(totalMark) ? totalMark : 0
    };
  }

  private normalizeWorkDetail(detail: WorkDetailDto): WorkDetailDto {
    const raw = detail as unknown as Record<string, unknown>;
    const totalMarkRaw = raw.totalMark ?? raw.total_mark ?? raw.maxScore ?? 0;
    const totalMark = Number(totalMarkRaw);

    const learners = Array.isArray(detail.learners)
      ? detail.learners.map(learner => this.normalizeWorkDetailLearner(learner, totalMark))
      : [];

    return {
      ...detail,
      totalMark: Number.isFinite(totalMark) ? totalMark : 0,
      learners
    };
  }

  private normalizeWorkDetailLearner(learner: WorkLearnerMarkDto, parentTotalMark: number): WorkLearnerMarkDto {
    const raw = learner as unknown as Record<string, unknown>;
    const totalMarkRaw = raw.totalMark ?? raw.total_mark ?? parentTotalMark;
    const markObtainedRaw = raw.markObtained ?? raw.mark_obtained;
    const totalMark = Number(totalMarkRaw);
    const markObtained = markObtainedRaw === null || markObtainedRaw === undefined ? null : Number(markObtainedRaw);

    return {
      ...learner,
      totalMark: Number.isFinite(totalMark) ? totalMark : parentTotalMark,
      markObtained: markObtained !== null && Number.isFinite(markObtained) ? markObtained : null
    };
  }
}
