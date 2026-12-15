import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { QualitySampleDto } from '../quality/api';
import type { QualityShiftReportDto } from './api';
import { QualityShiftReport } from './QualityShiftReport';

function sample(
  n: number,
  passed: boolean,
  overrides: Partial<QualitySampleDto> = {},
): QualitySampleDto {
  return {
    id: n,
    sampleNumber: n,
    pieceWeight: 9,
    minPieceWeight: 8.5,
    maxPieceWeight: 9.5,
    cut: 'Good',
    solid: 'Good',
    colour: 'PureColor',
    passed,
    failures: [],
    notes: null,
    takenByName: 'Quality Controller',
    takenAt: '2026-12-14T08:30:00Z',
    ...overrides,
  };
}

const report: QualityShiftReportDto = {
  shiftReportId: 4,
  productionDate: '2026-12-14',
  shiftName: 'A',
  status: 'Closed',
  totals: { productName: null, samples: 3, passed: 2, failed: 1, passRate: 66.7 },
  products: [
    { productName: 'Normal Big Plate', samples: 3, passed: 2, failed: 1, passRate: 66.7 },
  ],
  rolls: [
    {
      runId: 1,
      rollCode: '01N1412260800-White',
      rollBarcode: '01N1412260800-WHITE',
      colorName: 'White',
      productId: 1,
      productName: 'Normal Big Plate',
      minPieceWeight: 8.5,
      maxPieceWeight: 9.5,
      productionLineName: 'Thermo',
      shiftName: 'A',
      productionDate: '2026-12-14',
      startedAt: '2026-12-14T08:00:00Z',
      finishedAt: null,
      inMachine: true,
      hasWarning: false,
      samples: [
        sample(1, true),
        sample(2, false, { pieceWeight: 10.1, cut: 'Bad', failures: ['weight', 'cut'] }),
        sample(3, true),
      ],
    },
  ],
};

describe('the Quality Control report for a shift (section 19.67)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
  });

  it('gives the totals and every sample with what failed it', () => {
    render(
      <LanguageProvider>
        <QualityShiftReport report={report} />
      </LanguageProvider>,
    );

    expect(screen.getAllByText('66.7%')).toHaveLength(2);
    expect(screen.getByText('01N1412260800-White')).toBeInTheDocument();
    // The failed sample says why, and its weight stands out.
    expect(screen.getByText(/weight out of range, bad cut/)).toBeInTheDocument();
    expect(screen.getByText('10.1')).toHaveClass('text-bad');
  });

  it('says so when nothing was sampled', () => {
    render(
      <LanguageProvider>
        <QualityShiftReport
          report={{
            ...report,
            totals: {
              productName: null,
              samples: 0,
              passed: 0,
              failed: 0,
              passRate: null,
            },
            products: [],
            rolls: [],
          }}
        />
      </LanguageProvider>,
    );

    expect(screen.getByText(/No Quality Control sample was taken/)).toBeInTheDocument();
  });
});
