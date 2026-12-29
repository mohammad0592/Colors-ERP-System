import { describe, expect, it } from 'vitest';
import {
  ALL_TIME,
  includes,
  parsePeriod,
  periodAround,
  periodName,
  periodText,
  rangeOf,
  stepPeriod,
} from './period';

describe('a period', () => {
  it('is the whole month or year a day falls in, to its last day', () => {
    expect(periodAround('month', '2028-02-10')).toEqual({
      grain: 'month',
      from: '2028-02-01',
      to: '2028-02-29',
    });
    expect(periodAround('year', '2026-12-29')).toMatchObject({
      from: '2026-01-01',
      to: '2026-12-31',
    });
  });

  it('has weeks from Sunday to Saturday, across a new year', () => {
    // 29 December 2026 is a Tuesday.
    expect(periodAround('week', '2026-12-29')).toMatchObject({
      from: '2026-12-27',
      to: '2027-01-02',
    });
    expect(periodAround('week', '2026-12-27').from).toBe('2026-12-27');
  });

  it('steps back over a new year and never skips a short month', () => {
    const january = periodAround('month', '2026-01-31');
    expect(stepPeriod(january, -1).from).toBe('2025-12-01');
    expect(stepPeriod(january, 1)).toMatchObject({
      from: '2026-02-01',
      to: '2026-02-28',
    });
    expect(stepPeriod(periodAround('day', '2026-03-01'), -1).from).toBe('2026-02-28');
    expect(stepPeriod(ALL_TIME, 1)).toBe(ALL_TIME);
  });

  it('comes back from the address as it went in', () => {
    for (const grain of ['day', 'week', 'month', 'year'] as const) {
      const period = periodAround(grain, '2026-12-29');
      expect(parsePeriod(periodText(period))).toEqual(period);
    }
    const open = rangeOf('2026-12-01', null);
    expect(parsePeriod(periodText(open))).toEqual(open);
    expect(periodText(ALL_TIME)).toBe('');
  });

  it('reads an address that makes no sense as no limit', () => {
    for (const text of ['', 'month.2026-13', 'day.2026-02-31', 'year.x', 'decade.2020']) {
      expect(parsePeriod(text)).toEqual(ALL_TIME);
    }
  });

  it('puts two days typed the wrong way round in order', () => {
    expect(rangeOf('2026-12-20', '2026-12-01')).toMatchObject({
      from: '2026-12-01',
      to: '2026-12-20',
    });
  });

  it('says what it is and what is in it', () => {
    expect(periodName(periodAround('month', '2026-12-29'), 'en')).toBe('December 2026');
    expect(periodName(periodAround('week', '2026-12-29'), 'en')).toBe(
      '27/12/2026 – 02/01/2027',
    );
    expect(includes(rangeOf(null, '2026-12-01'), '2026-12-01')).toBe(true);
    expect(includes(rangeOf(null, '2026-12-01'), '2026-12-02')).toBe(false);
  });
});
