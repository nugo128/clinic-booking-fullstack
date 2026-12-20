// Which ClinicApi this build uses. The demo build swaps this file for api-provider.demo.ts (angular.json),
// so the production bundle never contains the fake back end and vice versa.
import { Provider } from '@angular/core';
import { ClinicApi } from './core/clinic-api';
import { HttpClinicApi } from './core/http-clinic-api';

export const clinicApiProvider: Provider = { provide: ClinicApi, useClass: HttpClinicApi };
