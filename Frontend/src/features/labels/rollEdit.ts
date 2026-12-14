/**
 * Whether the administrator may edit a roll from Inventory (specification section 19.64):
 * waiting for its test or its weight, or ready for the thermo. Once a roll has been in the
 * thermo — even taken out unfinished — the run was fed on its figures.
 *
 * Compared without case or spaces. The list writes the status as words, "Needs test", and
 * matching it letter for letter against "Needs Test" once hid the button from every roll
 * still waiting for its test.
 */
export function canEditRoll(status: string): boolean {
  const plain = status.replace(/\s+/g, '').toLowerCase();
  return plain === 'needstest' || plain === 'available';
}
