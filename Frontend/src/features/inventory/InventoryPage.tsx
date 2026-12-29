import { type ReactElement } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Icon } from '../../components/ui/Icon';
import { PageHeader } from '../../components/ui/PageHeader';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { RoleNames } from '../../lib/roles';
import {
  bagAndPalletRoles,
  packingMaterialRoles,
  rawMaterialRoles,
  rollRoles,
} from '../../routes/access';
import { ProducedStockTab } from '../labels/ProducedStockTab';
import { RecycledStockTab } from '../recycler/RecycledStockTab';
import { MaterialsTab } from './MaterialsTab';

type Section = 'raw' | 'recycled' | 'packing' | 'Roll' | 'Bag' | 'Pallet';

/**
 * What is in the store (specification section 6), a tab for each kind of stock.
 *
 * Materials are weighed and counted in their own unit, and split by their category's
 * "issued on tickets" flag, not by the category's name: a material added in master data
 * lands in the right tab by itself. Rolls, bags and pallets are individual things, each with
 * its own label.
 *
 * The tab, the days chosen and the filters are in the address (section 19.78), so coming
 * back from a roll's history finds the page as it was left.
 */
export function InventoryPage(): ReactElement {
  const { t } = useTranslation();
  const { hasRole } = useAuth();
  const [params, setParams] = useSearchParams();
  const canReceive = hasRole(
    RoleNames.Administrator,
    RoleNames.InventoryManagerP,
    RoleNames.InventoryManagerR,
  );
  // Each job sees its own part of the store (sections 19.32 and 19.37): the thermo
  // operator the packing but not the raw material, the extruder operator no bags or
  // pallets, the raw storekeeper the raw material and nothing else. The server sends each
  // only his kind of material, and refuses the rest.
  const seesRaw = hasRole(...rawMaterialRoles);
  const seesPacking = hasRole(...packingMaterialRoles);
  const seesRolls = hasRole(...rollRoles);
  const seesBags = hasRole(...bagAndPalletRoles);

  const tabs: { key: Section; icon: string; label: string }[] = [
    ...(seesRaw
      ? [{ key: 'raw' as const, icon: 'inventory', label: t('inventory.rawMaterials') }]
      : []),
    // Recycled material by colour, in its containers (section 19.48).
    ...(seesRaw
      ? [
          {
            key: 'recycled' as const,
            icon: 'recycler',
            label: t('inventory.recycledTab'),
          },
        ]
      : []),
    ...(seesPacking
      ? [
          {
            key: 'packing' as const,
            icon: 'packaging',
            label: t('inventory.packingMaterials'),
          },
        ]
      : []),
    ...(seesRolls
      ? [{ key: 'Roll' as const, icon: 'roll', label: t('term.rolls') }]
      : []),
    ...(seesBags
      ? [
          { key: 'Bag' as const, icon: 'bag', label: t('term.bags') },
          { key: 'Pallet' as const, icon: 'pallet', label: t('term.pallets') },
        ]
      : []),
  ];

  // An address can name a tab this person does not have, or none.
  const section =
    tabs.find((tab) => tab.key === params.get('tab'))?.key ?? tabs[0]?.key ?? null;

  /**
   * Another tab, on the same days. The other filters stay behind: a recipe chosen for the
   * rolls means nothing among the bags.
   */
  function show(next: Section, filters: Record<string, string> = {}): void {
    const period = params.get('period');
    setParams({ tab: next, ...(period === null ? {} : { period }), ...filters });
  }

  return (
    <>
      <PageHeader
        title={t('page.inventory.title')}
        subtitle={t('page.inventory.subtitle')}
        actions={
          canReceive ? (
            <Link
              to="/inventory/receive"
              className="btn-primary h-touch w-auto px-5 text-base"
            >
              {t('inventory.receiveMaterials')}
            </Link>
          ) : undefined
        }
      />

      <nav
        aria-label={t('page.inventory.title')}
        className="no-scrollbar mb-4 flex overflow-x-auto overflow-y-hidden border-b border-line"
      >
        {tabs.map((tab) => (
          <button
            key={tab.key}
            // On a phone the tab opened may be off the side.
            ref={section === tab.key ? bringIntoView : undefined}
            type="button"
            aria-current={section === tab.key ? 'page' : undefined}
            onClick={() => {
              show(tab.key);
            }}
            className={[
              'flex min-h-touch items-center gap-2 border-b-2 px-3 text-sm font-semibold whitespace-nowrap transition-colors',
              section === tab.key
                ? 'border-brand-600 text-brand-700'
                : 'border-transparent text-ink-soft hover:border-line hover:text-ink',
            ].join(' ')}
          >
            <Icon name={tab.icon} className="size-4 shrink-0" />
            {tab.label}
          </button>
        ))}
      </nav>

      {/* Keyed by the tab, so nothing typed or opened in one carries over to another. */}
      {(section === 'raw' || section === 'packing') && (
        <MaterialsTab
          key={section}
          scope={section === 'raw' ? 'RawOnly' : 'PackingOnly'}
          onOpenColour={(colour) => {
            show('recycled', colour === null ? {} : { colour: String(colour) });
          }}
        />
      )}
      {section === 'recycled' && <RecycledStockTab />}
      {(section === 'Roll' || section === 'Bag' || section === 'Pallet') && (
        <ProducedStockTab key={section} kind={section} />
      )}
    </>
  );
}

function bringIntoView(tab: HTMLElement | null): void {
  tab?.scrollIntoView({ inline: 'nearest', block: 'nearest' });
}
