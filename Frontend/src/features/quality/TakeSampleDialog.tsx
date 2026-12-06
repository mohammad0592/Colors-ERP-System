import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import type { TranslationKey } from '../../lib/i18n/en';
import { ApiError } from '../../lib/apiClient';
import {
  colourKeys,
  failureKeys,
  failuresOf,
  gradeKeys,
  qualityApi,
  type QualityRunDto,
  type SampleColour,
  type SampleGrade,
} from './api';

interface TakeSampleDialogProps {
  run: QualityRunDto;
  onClose: () => void;
  onSaved: (run: QualityRunDto) => void;
}

const grades: SampleGrade[] = ['Bad', 'Acceptable', 'Good'];
const colours: SampleColour[] = ['PureColor', 'MixColor'];

/**
 * One sample of a roll in the thermo (section 19.46): one piece weighed in grams, and the
 * cut, how solid it is and its colour each chosen. The verdict shows as it is filled in,
 * so the man sees at once whether the operator has to be told; the server judges the
 * sample that is saved.
 */
export function TakeSampleDialog({
  run,
  onClose,
  onSaved,
}: TakeSampleDialogProps): ReactElement {
  const { t } = useTranslation();
  const [weight, setWeight] = useState('');
  const [cut, setCut] = useState<SampleGrade | null>(null);
  const [solid, setSolid] = useState<SampleGrade | null>(null);
  const [colour, setColour] = useState<SampleColour | null>(null);
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  const weightNumber = Number(weight);
  const weightGiven =
    weight.trim() !== '' && Number.isFinite(weightNumber) && weightNumber > 0;
  const complete = weightGiven && cut !== null && solid !== null && colour !== null;
  const min = run.minPieceWeight ?? 0;
  const max = run.maxPieceWeight ?? 0;
  const failures = complete ? failuresOf(weightNumber, min, max, cut, solid, colour) : [];

  async function save(): Promise<void> {
    if (!complete) {
      return;
    }
    setError(null);
    setIsSaving(true);
    try {
      onSaved(
        await qualityApi.takeSample(run.runId, {
          pieceWeight: weightNumber,
          cut,
          solid,
          colour,
          notes: notes.trim() === '' ? null : notes.trim(),
        }),
      );
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal title={`${t('quality.takeSample')} — ${run.rollCode}`} onClose={onClose}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <p className="mb-4 text-sm text-ink-muted">
          {run.productName} · {run.colorName} · {t('quality.sample')}{' '}
          {run.samples.length + 1}
        </p>

        <div className="mb-4">
          <label className="field-label" htmlFor="sample-weight">
            {t('quality.weightOfPiece')}
          </label>
          <input
            id="sample-weight"
            type="number"
            inputMode="decimal"
            step="0.01"
            min="0"
            className="field-input"
            value={weight}
            disabled={isSaving}
            onChange={(event) => {
              setWeight(event.target.value);
            }}
          />
          <p className="mt-1 text-xs text-ink-muted">
            {t('quality.acceptable')}: {String(min)}–{String(max)} g
          </p>
        </div>

        <Choice
          label={t('quality.cut')}
          options={grades}
          words={gradeKeys}
          value={cut}
          onChange={setCut}
          disabled={isSaving}
        />
        <Choice
          label={t('quality.solid')}
          options={grades}
          words={gradeKeys}
          value={solid}
          onChange={setSolid}
          disabled={isSaving}
        />
        <Choice
          label={t('quality.colour')}
          options={colours}
          words={colourKeys}
          value={colour}
          onChange={setColour}
          disabled={isSaving}
        />

        <div className="mb-4">
          <label className="field-label" htmlFor="sample-notes">
            {t('field.note')}{' '}
            <span className="font-normal text-ink-muted">(optional)</span>
          </label>
          <input
            id="sample-notes"
            className="field-input"
            maxLength={500}
            value={notes}
            disabled={isSaving}
            onChange={(event) => {
              setNotes(event.target.value);
            }}
          />
        </div>

        {/* The verdict, as the server will give it. */}
        {complete && (
          <p
            className={[
              'mb-4 rounded-control border border-s-4 px-4 py-3 text-sm font-medium',
              failures.length === 0
                ? 'border-ok/30 border-s-ok bg-ok-soft text-ok'
                : 'border-bad/30 border-s-bad bg-bad-soft text-bad',
            ].join(' ')}
          >
            {failures.length === 0
              ? t('quality.willPass')
              : `${t('quality.willFail')}: ${failures.map((f) => t(failureKeys[f])).join(', ')}. ${t('quality.willWarn')}`}
          </p>
        )}

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button type="submit" className="btn-primary" disabled={isSaving || !complete}>
          {isSaving ? 'Saving…' : t('quality.saveSample')}
        </button>
      </form>
    </Modal>
  );
}

/** One of a few choices, as large buttons side by side: pressed with a glove on a tablet. */
function Choice<T extends string>({
  label,
  options,
  words,
  value,
  onChange,
  disabled,
}: {
  label: string;
  options: T[];
  words: Record<T, TranslationKey>;
  value: T | null;
  onChange: (value: T) => void;
  disabled: boolean;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <fieldset className="mb-4 border-0 p-0">
      <legend className="field-label">{label}</legend>
      <div className="flex gap-2">
        {options.map((option) => (
          <button
            key={option}
            type="button"
            aria-pressed={value === option}
            disabled={disabled}
            onClick={() => {
              onChange(option);
            }}
            className={[
              'min-h-touch flex-1 rounded-control border px-3 text-sm font-semibold transition-colors',
              value === option
                ? 'border-brand-600 bg-brand-600 text-white'
                : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
            ].join(' ')}
          >
            {t(words[option])}
          </button>
        ))}
      </div>
    </fieldset>
  );
}
