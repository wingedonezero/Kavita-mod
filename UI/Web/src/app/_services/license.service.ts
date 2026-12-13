import {Injectable, signal} from '@angular/core';
import {LicenseInfo} from "../_models/kavitaplus/license-info";

/**
 * Kavita-mod: Kavita+ is not used in this fork. There is never a licence, and nothing is asked of the server.
 * The read-only signals stay so that any remaining Kavita+ gate in the UI stays hidden.
 */
@Injectable({
  providedIn: 'root'
})
export class LicenseService {
  /** Does the server have an active license (always false) */
  public readonly hasActiveLicense = signal<boolean>(false).asReadonly();

  /** Does the server have a license stored (always false) */
  public readonly hasLicenseOnFile = signal<boolean>(false).asReadonly();

  /** License info (always null) */
  public readonly licenseInfo = signal<LicenseInfo | null>(null).asReadonly();
}
