export interface AddressDto {
  addressId?: number | null;
  addressLine1: string;
  addressLine2: string;
  city: string;
  provinceState: string;
  postalCode: string;
  country: string;
}

export interface AllUsersDirectoryDto {
  sourceId: number;
  sourceType: string;
  name: string;
  email: string;
  userType: string;
  address: AddressDto;
}

export interface LearnerDto {
  id: number;
  firstName: string;
  surname: string;
  grade: string;
  dateOfBirth: string;
  learnerType: string;
  address: AddressDto;
  parentGuardian: ParentGuardianDto;
}

export interface StaffDto {
  staffId: number;
  legacyId?: number | null;
  nationalId: string;
  schoolId: number;
  userId?: number | null;
  firstName: string;
  surname: string;
  role: string;
  email: string;
  phone: string;
  address: AddressDto;
  status: string;
  createdAt: string;
  updatedAt: string;
}

export interface StaffDocumentDto {
  documentId: number;
  staffId: number;
  documentName: string;
  documentType: string;
  uploadedAt: string;
}

export interface LearnerDocumentDto {
  documentId: number;
  learnerId: number;
  documentName: string;
  documentType: string;
  uploadedAt: string;
}

export interface StaffUpsertRequest {
  nationalId: string;
  userId?: number | null;
  firstName: string;
  surname: string;
  role: string;
  email: string;
  phone: string;
  address: AddressDto;
  status: string;
}

export interface ParentGuardianDto {
  firstName: string;
  surname: string;
  phoneNumber: string;
  emailAddress: string;
  relationshipToLearner: string;
  address: AddressDto;
}

export interface CreateLearnerRequestDto {
  firstName: string;
  surname: string;
  grade: string;
  dateOfBirth: string;
  learnerType: string;
  address: AddressDto;
  parentGuardian: ParentGuardianDto;
}

export interface SubjectDto {
  id: number;
  name: string;
  code: string;
  isActive: boolean;
}

export interface GradeDto {
  id: number;
  name: string;
}

export interface SubjectScoreDto {
  learnerId?: number;
  subjectId: number;
  subject: string;
  possibleMark: number;
  pupilMark: number;
  grade: string;
  teacherComments: string;
  score?: number;
}

export interface SubjectScoreUpsertRequest {
  learnerId: number;
  subjectId: number;
  possibleMark: number;
  pupilMark: number;
  grade: string;
  teacherComments: string;
  score?: number;
}

export interface LearnerReportResponseDto {
  schoolName: string;
  learnerName: string;
  grade: string;
  subjects: SubjectScoreDto[];
  average: number;
}

export interface TeacherLookupDto {
  teacherId: number;
  name: string;
  email: string;
  role: string;
}

export interface LearnerLookupDto {
  learnerId: number;
  firstName: string;
  surname: string;
  grade: string;
}

export interface ClassDto {
  id: number;
  schoolId: number;
  name: string;
  grade: string;
  academicYear: number;
  teacherId: number;
  teacherName: string;
  learnerIds: number[];
}

export interface CreateClassRequestDto {
  name: string;
  grade: string;
  teacherId: number;
  learnerIds: number[];
  academicYear: number;
}

export interface UpdateClassRequestDto {
  name: string;
  grade: string;
  teacherId: number;
  academicYear: number;
}

export interface ClassAssignedSubjectDto {
  subjectId: number;
  name: string;
  code: string;
}

export interface ClassDetailDto {
  id: number;
  schoolId: number;
  name: string;
  grade: string;
  teacherId: number;
  teacherName: string;
  learners: LearnerLookupDto[];
  subjects: ClassAssignedSubjectDto[];
}

export interface AttendanceRecordDto {
  recordID: number;
  learnerID: number;
  learnerName: string;
  status: 'Present' | 'Absent';
}

export interface AttendanceSessionDto {
  sessionID: number;
  classID: number;
  sessionDate: string;
  isSubmitted: boolean;
  records: AttendanceRecordDto[];
}

export interface InitiateAttendanceRequestDto {
  sessionDate: string;
}

export interface SaveAttendanceRequestDto {
  records: Array<{
    learnerID: number;
    status: 'Present' | 'Absent';
  }>;
}

export interface SubjectUpsertRequestDto {
  name: string;
  code: string;
  isActive: boolean;
}

export interface LearnerAcademicRecordDto {
  subjectName: string;
  assessmentOrExamName: string;
  subjectCode: string;
  termOrPeriod: string;
  gradeOrMarkPercent: number;
  grade: string;
  teacherRemarks: string;
}

export interface LearnerDetailDto {
  learnerId: number;
  firstName: string;
  surname: string;
  grade: string;
  learnerType: string;
  dateOfBirth: string;
  parentGuardianContact: string;
  address: AddressDto;
  parentGuardian: ParentGuardianDto;
  academicRecords: LearnerAcademicRecordDto[];
}

export interface LearnerReportPreviewDto {
  term: string;
  year: number;
}

export interface WorkDto {
  id: number;
  schoolId: number;
  title: string;
  subjectId: number;
  subjectName: string;
  description: string;
  workTypeId: number;
  workType: string;
  term: string;
  classId: number;
  className: string;
  dueDate: string;
  totalMark: number;
  isArchived: boolean;
}

export interface WorkUpsertRequestDto {
  title: string;
  subjectId: number;
  description: string;
  workTypeId: number;
  term: string;
  classId: number;
  dueDate: string;
  totalMark: number;
}

export interface TermAssessmentReportItemDto {
  title: string;
  workType: string;
  mark: number;
  totalMark: number;
}

export interface WorkTypeLookupDto {
  id: number;
  name: string;
}

export interface WorkLearnerMarkDto {
  learnerId: number;
  learnerName: string;
  grade: string;
  totalMark: number;
  markObtained: number | null;
  comment: string;
}

export interface WorkDetailDto {
  workId: number;
  classId: number;
  title: string;
  subjectName: string;
  workType: string;
  dueDate: string;
  totalMark: number;
  learners: WorkLearnerMarkDto[];
}

export interface WorkLearnerMarkUpsertDto {
  learnerId: number;
  markObtained: number | null;
  comment: string;
}

export interface SaveWorkMarksRequestDto {
  marks: WorkLearnerMarkUpsertDto[];
}
