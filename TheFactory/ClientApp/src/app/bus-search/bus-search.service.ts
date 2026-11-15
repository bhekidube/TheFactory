import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { EMPTY, Observable, catchError, concat, defer, of, tap, throwError } from 'rxjs';
import { environment } from '../../environments/environment';

export interface BusResult {
  busName: string;
  from: string;
  to: string;
  date: string;
  departureTime: string;
  arrivalTime: string;
  price: number;
}

@Injectable({ providedIn: 'root' })
export class BusSearchService {
  constructor(private http: HttpClient) {}

  getRouteTrips(fromId: number, toId: number, date: string): Observable<any[]> {
    const cacheKey = `timetable_${fromId}_${toId}_${date}`;

    return defer(() => {
      const cachedTrips = this.readCache(cacheKey);
      const freshTrips = this.http.get<any[]>(`${environment.apiBaseUrl}/api/BusTrips/GetRouteTrips`, {
        params: { departureDate: date, fromId, toId }
      }).pipe(
        tap(trips => this.writeCache(cacheKey, trips)),
        catchError(error => cachedTrips ? EMPTY : throwError(() => error))
      );

      return cachedTrips ? concat(of(cachedTrips), freshTrips) : freshTrips;
    });
  }

  getBuses(from: string, to: string, date: string): Observable<BusResult[]> {
    return this.http.get<BusResult[]>('/api/bus', {
      params: { from, to, date }
    });
  }

  private readCache(cacheKey: string): any[] | null {
    if (typeof localStorage === 'undefined') {
      return null;
    }

    try {
      const cached = localStorage.getItem(cacheKey);
      const parsed = cached ? JSON.parse(cached) : null;
      return Array.isArray(parsed) ? parsed : null;
    } catch {
      return null;
    }
  }

  private writeCache(cacheKey: string, trips: any[]): void {
    if (typeof localStorage === 'undefined') {
      return;
    }

    try {
      localStorage.setItem(cacheKey, JSON.stringify(trips));
    } catch {
      // Storage can be unavailable or full; the in-memory response still renders.
    }
  }
}