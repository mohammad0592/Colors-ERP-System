import { describe, expect, it } from 'vitest';
import { describeMeasure, figure, measureParts, usedOf } from './measure';

describe('packing figures (section 19.39)', () => {
  it('shows the count and the weight side by side', () => {
    expect(describeMeasure(7, 2, 'pcs')).toBe('7 pcs · 2 kg');
  });

  it('leaves out a figure that was never given', () => {
    expect(describeMeasure(7, null, 'pcs')).toBe('7 pcs');
    expect(describeMeasure(null, 5.1, 'pcs')).toBe('5.1 kg');
    expect(describeMeasure(null, null, 'pcs')).toBe('—');
    expect(measureParts(null, null, 'pcs')).toEqual([]);
  });

  it('works out what was used as the server does', () => {
    expect(usedOf(7, 2)).toBe(5);
    // Nothing back yet is all of it used.
    expect(usedOf(2, null)).toBe(2);
    // Never given on the way out: there is nothing to subtract from.
    expect(usedOf(null, 1)).toBeNull();
    // Floating point would make this 4.799999…
    expect(usedOf(5.1, 0.3)).toBe(4.8);
  });

  it('reads only a figure above nothing from a box', () => {
    expect(figure('7')).toBe(7);
    expect(figure('0.5')).toBe(0.5);
    expect(figure('')).toBeNull();
    expect(figure('  ')).toBeNull();
    expect(figure(undefined)).toBeNull();
    expect(figure('0')).toBeNull();
    expect(figure('-2')).toBeNull();
  });
});
