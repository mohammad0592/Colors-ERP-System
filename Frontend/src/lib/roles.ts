import { wordFor } from './words';

/**
 * The ten roles, mirroring Colors.Domain.Constants.RoleNames on the server.
 *
 * Written as constants, never as loose strings: a typo in a role name would hide a
 * menu item with no error and nothing to search for. The `as const` makes any typo
 * a build error instead.
 */
export const RoleNames = {
  Administrator: 'Administrator',
  Supervisor: 'Supervisor',
  /** The store, all but the raw material (section 19.37). */
  InventoryManagerP: 'InventoryManagerP',
  /** The raw material only (section 19.37). */
  InventoryManagerR: 'InventoryManagerR',
  ExtruderOperator: 'ExtruderOperator',
  ThermoOperator: 'ThermoOperator',
  RecyclerOperator: 'RecyclerOperator',
  /** Samples the rolls in the thermo (section 19.46). */
  QualityController: 'QualityController',
  /** The computer with the label printer (section 19.13). */
  LabelPrinter: 'LabelPrinter',
  /** Counts the warehouse in a stocktake (section 19.66). */
  Stocktaker: 'Stocktaker',
} as const;

export type RoleName = (typeof RoleNames)[keyof typeof RoleNames];

/** What each role is called on screen, for the header and the user list. */
export const roleLabels: Record<RoleName, string> = {
  Administrator: 'Administrator',
  Supervisor: 'Supervisor',
  InventoryManagerP: 'Inventory Manager - P',
  InventoryManagerR: 'Inventory Manager - R',
  ExtruderOperator: 'Extruder Operator',
  ThermoOperator: 'Thermo Operator',
  RecyclerOperator: 'Recycler Operator',
  QualityController: 'Quality Controller',
  LabelPrinter: 'Label Printer',
  Stocktaker: 'Stocktaker',
};

/**
 * Turns a stored role name into something readable, unchanged if unknown.
 *
 * Widened on purpose: the role arrives from the server as a plain string, so a role
 * added there before the client knows about it must show its raw name rather than
 * crash or render "undefined".
 */
const lookup: Record<string, string> = roleLabels;

export function labelForRole(role: string): string {
  return wordFor(lookup, role);
}
