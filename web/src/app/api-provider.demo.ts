// GitHub Pages build: the in-browser fake back end answers every call.
import { Provider } from '@angular/core';
import { ClinicApi } from './core/clinic-api';
import { DemoClinicApi } from './data/demo-clinic-api';

export const clinicApiProvider: Provider = { provide: ClinicApi, useClass: DemoClinicApi };
