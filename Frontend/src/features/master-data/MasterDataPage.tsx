import { useState, type ReactElement } from 'react';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { RoleNames } from '../../lib/roles';
import type { TranslationKey } from '../../lib/i18n/en';
import { PageHeader } from '../../components/ui/PageHeader';
import {
  colorsApi,
  materialCategoriesApi,
  productionLinesApi,
  productTypesApi,
  shiftsApi,
  unitsApi,
} from './api';
import { FormulasTab } from './FormulasTab';
import { LookupTab } from './LookupTab';
import { MaterialsTab } from './MaterialsTab';
import { ProductCodesTab } from './ProductCodesTab';
import { ProductsTab } from './ProductsTab';
import { RollCodesTab } from './RollCodesTab';
import { QualityRangesTab } from './QualityRangesTab';

type TabId =
  | 'rawMaterials'
  | 'packagingMaterials'
  | 'units'
  | 'categories'
  | 'colors'
  | 'products'
  | 'productCodes'
  | 'rollCodes'
  | 'productTypes'
  | 'weightRanges'
  | 'formulas'
  | 'lines'
  | 'shifts';

const tabs: { id: TabId; label: TranslationKey }[] = [
  // Two tabs, not one: raw material goes out weighed on issue tickets, packaging is
  // counted. Which tab a material is on follows its category (section 19.22).
  { id: 'rawMaterials', label: 'md.rawMaterials' },
  { id: 'packagingMaterials', label: 'md.packagingMaterials' },
  { id: 'units', label: 'md.units' },
  { id: 'categories', label: 'md.categories' },
  { id: 'colors', label: 'md.colours' },
  { id: 'products', label: 'md.products' },
  // The code on every bag of a product in a colour (section 19.25).
  { id: 'productCodes', label: 'md.productCodes' },
  // The general code of each kind of roll — a main recipe in a colour (section 19.55).
  { id: 'rollCodes', label: 'md.rollCodes' },
  { id: 'productTypes', label: 'md.productTypes' },
  // What one piece of each product should weigh, for Quality Control (section 19.46).
  { id: 'weightRanges', label: 'md.weightRanges' },
  // What goes into the rolls of each main recipe in each colour (section 19.52).
  { id: 'formulas', label: 'md.formulas' },
  { id: 'lines', label: 'md.lines' },
  { id: 'shifts', label: 'md.shiftsTab' },
];

/**
 * Administration of the reference data every production screen depends on
 * (specification section 4). Delete works only while nothing references a row —
 * for typos and tests; anything already used can only be deactivated, so
 * historical records keep resolving.
 */
export function MasterDataPage(): ReactElement {
  const { t } = useTranslation();
  const { hasRole } = useAuth();
  // The supervisor comes here for the roll formulas only (section 19.52): he runs the mix
  // and knows when it changes. Everything else here stays the administrator's.
  const isAdministrator = hasRole(RoleNames.Administrator);
  const shownTabs = isAdministrator
    ? tabs
    : tabs.filter((entry) => entry.id === 'formulas');
  const [chosenTab, setTab] = useState<TabId>('rawMaterials');
  const tab = shownTabs.some((entry) => entry.id === chosenTab) ? chosenTab : 'formulas';

  return (
    <>
      {/* No subtitle: the tabs immediately below name every one of these, and say it
          without going out of date when a tab is added. */}
      <PageHeader title={t('page.masterData.title')} />

      <div className="mb-5 flex flex-wrap gap-2">
        {shownTabs.map((entry) => (
          <button
            key={entry.id}
            type="button"
            onClick={() => {
              setTab(entry.id);
            }}
            className={[
              'min-h-touch rounded-control px-4 text-sm font-semibold transition-colors',
              tab === entry.id
                ? 'bg-brand-600 text-white'
                : 'bg-surface text-ink-soft border border-line hover:border-brand-200 hover:text-brand-700',
            ].join(' ')}
          >
            {t(entry.label)}
          </button>
        ))}
      </div>

      {tab === 'rawMaterials' && <MaterialsTab key="raw" raw />}
      {tab === 'weightRanges' && <QualityRangesTab />}
      {tab === 'formulas' && <FormulasTab />}
      {tab === 'packagingMaterials' && <MaterialsTab key="packaging" raw={false} />}

      {tab === 'units' && (
        <LookupTab
          queryKey="units"
          client={unitsApi}
          itemWord="unit"
          fields={[
            { key: 'name', label: 'field.name' },
            {
              key: 'symbol',
              label: 'md.symbol',
              maxLength: 10,
              hint: 'Shown after every quantity — kg, pcs.',
            },
          ]}
        />
      )}

      {tab === 'categories' && (
        <LookupTab
          queryKey="material-categories"
          client={materialCategoriesApi}
          itemWord="category"
          itemWordPlural="categories"
          fields={[
            { key: 'name', label: 'field.name' },
            {
              key: 'issuedOnTickets',
              label: 'md.goesOnTicket',
              type: 'checkbox',
              hint: 'Raw material only. Packaging goes straight to the bench and is counted at the end of the shift from what was produced — putting it on a ticket would count it twice.',
            },
          ]}
        />
      )}

      {tab === 'colors' && (
        <LookupTab
          queryKey="colors"
          client={colorsApi}
          itemWord="colour"
          fields={[
            { key: 'name', label: 'field.name' },
            {
              key: 'code',
              label: 'md.codeLetter',
              maxLength: 1,
              hint: 'One letter A–Z, unique. It appears inside every roll code — the W in 01WN180726A.',
            },
          ]}
        />
      )}

      {tab === 'products' && <ProductsTab />}

      {tab === 'productCodes' && <ProductCodesTab />}
      {tab === 'rollCodes' && <RollCodesTab />}

      {tab === 'productTypes' && (
        <LookupTab
          queryKey="product-types"
          client={productTypesApi}
          itemWord="product type"
          fields={[{ key: 'name', label: 'field.name' }]}
        />
      )}

      {tab === 'lines' && (
        <LookupTab
          queryKey="production-lines"
          client={productionLinesApi}
          itemWord="line"
          fields={[
            { key: 'name', label: 'field.name' },
            {
              key: 'recordsMachineSettings',
              label: 'md.recordsSettings',
              type: 'checkbox',
              hint: t('md.settingsNote'),
            },
            // What the line does. Every screen filters on these, so a wrong tick shows
            // up as a missing line in a list rather than as a bad record.
            {
              key: 'makesRolls',
              label: 'md.mixesRolls',
              type: 'checkbox',
              hint: t('md.mixesNote'),
            },
            {
              key: 'formsBags',
              label: 'md.formsBags',
              type: 'checkbox',
              hint: t('md.formsNote'),
            },
            {
              key: 'takesRawMaterial',
              label: 'md.takesRaw',
              type: 'checkbox',
              hint: t('md.takesRawNote'),
            },
          ]}
        />
      )}

      {tab === 'shifts' && (
        <LookupTab
          queryKey="shifts"
          client={shiftsApi}
          itemWord="shift"
          fields={[
            { key: 'name', label: 'field.name' },
            { key: 'startTime', label: 'md.starts', type: 'time' },
            {
              key: 'endTime',
              label: 'md.ends',
              type: 'time',
              hint: '00:00 means midnight at the end of the day, as shift B uses it.',
            },
          ]}
        />
      )}
    </>
  );
}
