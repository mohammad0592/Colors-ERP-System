import { describe, expect, it } from 'vitest';
import { canEditRoll } from './rollEdit';

describe('which rolls the administrator may edit (section 19.64)', () => {
  it('takes the status however the list spells it', () => {
    // The list writes "Needs test"; the server's own name is NeedsTest.
    expect(canEditRoll('Needs test')).toBe(true);
    expect(canEditRoll('Needs Test')).toBe(true);
    expect(canEditRoll('NeedsTest')).toBe(true);
    expect(canEditRoll('Available')).toBe(true);
  });

  it('leaves alone a roll that has been in the thermo or is finished with', () => {
    for (const status of [
      'Not completed',
      'In thermo',
      'Processed',
      'Scrapped',
      'Cancelled',
    ]) {
      expect(canEditRoll(status)).toBe(false);
    }
  });
});
