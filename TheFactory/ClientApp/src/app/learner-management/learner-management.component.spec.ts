import { TestBed } from '@angular/core/testing';
import { RouterTestingModule } from '@angular/router/testing';
import { of } from 'rxjs';

import { LearnerManagementComponent } from './learner-management.component';
import { LearnerDto } from './learner-management.models';
import { LearnerManagementService } from '../services/learner-management.service';

describe('LearnerManagementComponent sorting', () => {
  let component: LearnerManagementComponent;
  let learnerService: jasmine.SpyObj<LearnerManagementService>;

  beforeEach(async () => {
    learnerService = jasmine.createSpyObj<LearnerManagementService>(
      'LearnerManagementService',
      ['getClasses', 'getAvailableClassYears', 'createClass', 'updateClass']
    );
    learnerService.getClasses.and.returnValue(of([]));
    learnerService.getAvailableClassYears.and.returnValue(of([]));

    await TestBed.configureTestingModule({
      imports: [RouterTestingModule],
      providers: [{ provide: LearnerManagementService, useValue: learnerService }]
    }).compileComponents();

    component = TestBed.createComponent(LearnerManagementComponent).componentInstance;
  });

  it('refetches classes for a selected year or all years', () => {
    component.selectedClassYear = 2024;
    component.onClassYearChange();
    expect(learnerService.getClasses).toHaveBeenCalledWith(2024, false);

    component.selectedClassYear = 'all';
    component.onClassYearChange();
    expect(learnerService.getClasses).toHaveBeenCalledWith(undefined, true);
  });

  it('defaults the add form year to the grid year or the current year for all years', () => {
    component.selectedClassYear = 2026;
    component.openAddClass();
    expect(component.selectedAcademicYear).toBe(2026);

    component.selectedClassYear = 'all';
    component.openAddClass();
    expect(component.selectedAcademicYear).toBe(component.currentAcademicYear);
  });

  it('preserves the class year when editing and requires a valid year', () => {
    component.openEditClass({
      id: 8,
      schoolId: 2,
      name: 'Room 1',
      grade: 'Grade 1',
      academicYear: 2024,
      teacherId: 3,
      teacherName: 'Teacher',
      learnerIds: []
    });

    expect(component.selectedAcademicYear).toBe(2024);
    component.selectedAcademicYear = 0;
    component.className = 'Room 1';
    component.selectedGrade = 'Grade 1';
    component.selectedTeacher = { teacherId: 3, name: 'Teacher', email: '', role: 'Teacher' };
    component.saveClass();

    expect(component.isAcademicYearValid).toBeFalse();
    expect(component.errorMessage).toBe('Select a valid academic year.');
    expect(learnerService.createClass).not.toHaveBeenCalled();
  });

  it('sends the selected year and switches the grid filter to the saved class year', () => {
    const savedClass = {
      id: 9,
      schoolId: 2,
      name: 'Room 2',
      grade: 'Grade 2',
      academicYear: 2027,
      teacherId: 4,
      teacherName: 'Teacher',
      learnerIds: []
    };
    learnerService.createClass.and.returnValue(of(savedClass));
    component.selectedClassYear = 2026;
    component.className = savedClass.name;
    component.selectedGrade = savedClass.grade;
    component.selectedAcademicYear = savedClass.academicYear;
    component.selectedTeacher = {
      teacherId: savedClass.teacherId,
      name: savedClass.teacherName,
      email: '',
      role: 'Teacher'
    };

    component.saveClass();

    expect(learnerService.createClass).toHaveBeenCalledWith(jasmine.objectContaining({
      academicYear: savedClass.academicYear
    }));
    expect(component.selectedClassYear).toBe(savedClass.academicYear);
    expect(learnerService.getClasses).toHaveBeenCalledWith(savedClass.academicYear, false);
  });

  it('sorts learner IDs numerically and toggles the sort direction', () => {
    component.learners = [
      createLearner(20, 'Sam', 'Zulu', '2', '2015-01-01'),
      createLearner(3, 'Ben', 'Alpha', '1', '2016-01-01'),
      createLearner(11, 'Kim', 'Bravo', '3', '2014-01-01')
    ];
    component.applySearch();

    component.sort('id');
    expect(component.filteredLearners.map(learner => learner.id)).toEqual([3, 11, 20]);

    component.sort('id');
    expect(component.filteredLearners.map(learner => learner.id)).toEqual([20, 11, 3]);
  });

  it('keeps empty values at the bottom and preserves sorting when filtering', () => {
    component.learners = [
      createLearner(1, 'Zoe', 'Zulu', '—', '2015-01-01'),
      createLearner(2, 'Alice', 'Alpha', '2', '2016-01-01'),
      createLearner(3, 'Alex', 'Bravo', '1', '2014-01-01')
    ];
    component.applySearch();
    component.sort('grade');

    expect(component.filteredLearners.map(learner => learner.id)).toEqual([3, 2, 1]);

    component.searchTerm = 'al';
    component.applySearch();

    expect(component.filteredLearners.map(learner => learner.id)).toEqual([3, 2]);
  });
});

function createLearner(
  id: number,
  firstName: string,
  surname: string,
  grade: string,
  dateOfBirth: string
): LearnerDto {
  const address = {
    addressLine1: '',
    addressLine2: '',
    city: '',
    provinceState: '',
    postalCode: '',
    country: ''
  };

  return {
    id,
    firstName,
    surname,
    grade,
    dateOfBirth,
    learnerType: 'FullDay',
    address,
    parentGuardian: {
      firstName: '',
      surname: '',
      phoneNumber: '',
      emailAddress: '',
      relationshipToLearner: '',
      address
    }
  };
}
