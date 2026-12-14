import { describe, expect, it } from 'vitest';
import { navigation } from '../components/layout/navigation';
import { RoleNames, type RoleName } from '../lib/roles';
import {
  bagAndPalletRoles,
  packingMaterialRoles,
  rawMaterialRoles,
  rollRoles,
  rolesFor,
  screenAccess,
  type ScreenPath,
} from './access';

/**
 * The menu and the route guard must offer the same screens to the same people.
 *
 * This is the test that pays for itself. The two lists used to be written by hand in
 * separate files, and they had drifted apart in six places — an inventory manager was
 * allowed into Reports with no link to click, a supervisor into Material Issue the same
 * way. Nothing on screen said so; you had to read two files side by side to see it.
 */

const everyRole: RoleName[] = Object.values(RoleNames);
const menuItems = navigation.flatMap((group) => group.items);

/** The sidebar's own rule, copied from Sidebar.tsx, and the dashboard's shortcuts. */
const menuShows = (roles: readonly string[] | undefined, held: RoleName): boolean =>
  roles === undefined || roles.includes(held);

/** The guard's own rule, copied from ProtectedRoute.tsx. */
const guardAllows = (path: ScreenPath, held: RoleName): boolean => {
  const roles = rolesFor(path);
  return roles === undefined || roles.includes(held);
};

describe('the menu and the route guard', () => {
  it('agree for every screen and every role', () => {
    const disagreements: string[] = [];

    for (const item of menuItems) {
      for (const role of everyRole) {
        const shown = menuShows(item.roles, role);
        const allowed = guardAllows(item.path, role);

        if (shown !== allowed) {
          disagreements.push(
            `${item.path} — ${role}: menu ${shown ? 'shows' : 'hides'} it, ` +
              `guard ${allowed ? 'allows' : 'blocks'} it`,
          );
        }
      }
    }

    expect(disagreements).toEqual([]);
  });

  it('offers every screen in the list to somebody', () => {
    // A screen nobody can reach is either a mistake in its role list or a screen that
    // should have been deleted. Either way it should not sit there unnoticed.
    const unreachable = (Object.keys(screenAccess) as ScreenPath[]).filter(
      (path) => !everyRole.some((role) => guardAllows(path, role)),
    );

    expect(unreachable).toEqual([]);
  });

  it('puts every menu item on a real screen', () => {
    // `path` is typed as ScreenPath so this cannot compile otherwise — but the check
    // stays, because the type would not survive somebody widening it to `string`.
    const orphans = menuItems.filter((item) => !(item.path in screenAccess));

    expect(orphans.map((item) => item.label)).toEqual([]);
  });
});

describe('who may open what', () => {
  /** Every screen a role can reach, by path, sorted. */
  const screensFor = (role: RoleName): string[] =>
    (Object.keys(screenAccess) as ScreenPath[])
      .filter((path) => guardAllows(path, role))
      .sort();

  it('lets the administrator everywhere', () => {
    // He answers for the system, and he is the one who fixes a shift somebody closed
    // by mistake at two in the morning (specification section 3).
    expect(screensFor(RoleNames.Administrator)).toEqual(Object.keys(screenAccess).sort());
  });

  it('keeps users to the administrator alone', () => {
    // User management decides who may sign in at all. Nobody else, not even the supervisor.
    const allowed = everyRole.filter((role) => guardAllows('/users', role));
    expect(allowed).toEqual([RoleNames.Administrator]);
  });

  it('lets the supervisor into master data for the roll formulas only', () => {
    // Master data changes every screen at once, so it is the administrator's — but the
    // supervisor keeps the roll formulas (section 19.52), the one tab he is shown there.
    const allowed = everyRole.filter((role) => guardAllows('/master-data', role));
    expect(allowed).toEqual([RoleNames.Administrator, RoleNames.Supervisor]);
  });

  it('gives both storekeepers the reports', () => {
    // The waste control report is the store's (specification section 7). This was the
    // bug once: the guard let him in and the menu gave him no way to get there.
    const reports = menuItems.find((item) => item.path === '/reports');
    expect(reports).toBeDefined();

    for (const role of [RoleNames.InventoryManagerP, RoleNames.InventoryManagerR]) {
      expect(guardAllows('/reports', role)).toBe(true);
      expect(menuShows(reports?.roles, role)).toBe(true);
    }
  });

  it('gives each storekeeper his own part of the store', () => {
    // Section 19.37: R the raw material and its tickets, P everything else.
    const raw = RoleNames.InventoryManagerR;
    const packing = RoleNames.InventoryManagerP;
    const includes = (list: readonly string[], role: string): boolean =>
      list.includes(role);

    // Both issue on tickets: R the raw material, P the packing (section 19.38). P was
    // left out once, so the packing storekeeper could not reach his own tickets.
    expect(guardAllows('/inventory/issue', raw)).toBe(true);
    expect(guardAllows('/inventory/issue', packing)).toBe(true);
    const issue = menuItems.find((item) => item.path === '/inventory/issue');
    expect(menuShows(issue?.roles, raw)).toBe(true);
    expect(menuShows(issue?.roles, packing)).toBe(true);
    expect(guardAllows('/inventory/receive', raw)).toBe(true);
    expect(guardAllows('/inventory/receive', packing)).toBe(true);

    expect(includes(rawMaterialRoles, raw)).toBe(true);
    expect(includes(packingMaterialRoles, raw)).toBe(false);
    expect(includes(rollRoles, raw)).toBe(false);
    expect(includes(bagAndPalletRoles, raw)).toBe(false);

    expect(includes(rawMaterialRoles, packing)).toBe(false);
    expect(includes(packingMaterialRoles, packing)).toBe(true);
    expect(includes(rollRoles, packing)).toBe(true);
    expect(includes(bagAndPalletRoles, packing)).toBe(true);
  });

  it('keeps the supervisor out of the store, the recipes and the audit log', () => {
    // Section 19.31: the store is the storekeeper's, and recipes and the log are the
    // administrator's.
    for (const path of ['/inventory/issue', '/recipes', '/audit'] as const) {
      expect(guardAllows(path, RoleNames.Supervisor)).toBe(false);

      const item = menuItems.find((entry) => entry.path === path);
      expect(menuShows(item?.roles, RoleNames.Supervisor)).toBe(false);
    }
  });

  it('keeps an operator off the lines that are not his', () => {
    // The recycler operator has no business on the extruder or the thermo screens.
    for (const path of [
      '/production/rolls',
      '/production/roll-tests',
      '/production/thermo',
      '/production/thermo-tests',
      '/production/pallets',
    ] as const) {
      expect(guardAllows(path, RoleNames.RecyclerOperator)).toBe(false);
    }

    expect(guardAllows('/production/recycler', RoleNames.RecyclerOperator)).toBe(true);
  });

  it('opens the store and the label lookup to everyone signed in', () => {
    // An operator about to start a batch needs to know the material is there, and
    // whoever is holding a label needs to know what is behind it. Neither writes
    // anything (specification sections 6 and 13).
    for (const role of everyRole) {
      expect(guardAllows('/inventory', role)).toBe(true);
      expect(guardAllows('/trace', role)).toBe(true);
      expect(guardAllows('/', role)).toBe(true);
    }
  });

  it('does not let a role with no production job onto a production screen', () => {
    // The storekeepers receive and issue. They do not run a machine.
    for (const path of [
      '/production/rolls',
      '/production/thermo',
      '/production/pallets',
      '/production/recycler',
    ] as const) {
      expect(guardAllows(path, RoleNames.InventoryManagerP)).toBe(false);
      expect(guardAllows(path, RoleNames.InventoryManagerR)).toBe(false);
    }
  });

  it("gives the thermoforming operator his line's screens and nothing else of production", () => {
    const thermo = RoleNames.ThermoOperator;
    const his = [
      '/inventory',
      '/trace',
      '/production/thermo',
      '/production/thermo-tests',
      '/production/pallets',
      '/production/shift-config/thermo',
      // Packing to his own line (section 19.60).
      '/inventory/issue',
    ] as const;
    const notHis = [
      '/inventory/receive',
      '/production/rolls',
      '/production/roll-tests',
      '/production/dispatch',
      '/production/recycler',
      '/production/shift-config/extruder',
      '/production/shift-config/recycler',
    ] as const;

    for (const path of his) {
      expect(guardAllows(path, thermo)).toBe(true);
    }
    for (const path of notHis) {
      expect(guardAllows(path, thermo)).toBe(false);
    }

    // In Inventory, the packing he uses but never the raw material (section 19.32).
    expect((rawMaterialRoles as readonly string[]).includes(thermo)).toBe(false);
    expect((packingMaterialRoles as readonly string[]).includes(thermo)).toBe(true);
    expect((bagAndPalletRoles as readonly string[]).includes(thermo)).toBe(true);
  });

  it('shows the extruder operator the materials and rolls but no bags or pallets', () => {
    const extruder = RoleNames.ExtruderOperator;

    expect((rawMaterialRoles as readonly string[]).includes(extruder)).toBe(true);
    expect((packingMaterialRoles as readonly string[]).includes(extruder)).toBe(true);
    expect((bagAndPalletRoles as readonly string[]).includes(extruder)).toBe(false);
  });

  it('lets both line operators issue material to their own line', () => {
    // Section 19.60: the extruder operator raw material and packing, the thermo operator
    // packing; which line is checked on the ticket. The recycler operator does not.
    const issue = menuItems.find((item) => item.path === '/inventory/issue');
    for (const role of [RoleNames.ExtruderOperator, RoleNames.ThermoOperator]) {
      expect(guardAllows('/inventory/issue', role)).toBe(true);
      expect(menuShows(issue?.roles, role)).toBe(true);
    }
    expect(guardAllows('/inventory/issue', RoleNames.RecyclerOperator)).toBe(false);
  });
});

describe('the shift configuration, one screen per line', () => {
  const configs = {
    extruder: '/production/shift-config/extruder',
    thermo: '/production/shift-config/thermo',
    recycler: '/production/shift-config/recycler',
  } as const;

  it("opens to each line's operator only his own line's screen", () => {
    // Section 19.18: each operator fills in his own line, so that is the one he sees.
    const own: [RoleName, keyof typeof configs][] = [
      [RoleNames.ExtruderOperator, 'extruder'],
      [RoleNames.ThermoOperator, 'thermo'],
      [RoleNames.RecyclerOperator, 'recycler'],
    ];

    for (const [role, line] of own) {
      for (const [other, path] of Object.entries(configs)) {
        expect(guardAllows(path, role)).toBe(other === line);
      }
    }
  });

  it('opens all three to the supervisor and the administrator', () => {
    // They answer for every line, and the meter heads all three screens.
    for (const path of Object.values(configs)) {
      expect(guardAllows(path, RoleNames.Supervisor)).toBe(true);
      expect(guardAllows(path, RoleNames.Administrator)).toBe(true);
    }
  });
});

describe('the menu', () => {
  const production = navigation.find((group) => group.heading === 'nav.production');

  it("splits Production into the three lines, in the factory's order", () => {
    expect(production?.sections.map((section) => section.heading)).toEqual([
      'nav.extruder',
      'nav.thermoforming',
      'nav.recycle',
    ]);
    expect(
      production?.sections.map((section) => section.items.map((item) => item.path)),
    ).toEqual([
      [
        '/production/rolls',
        '/production/roll-tests',
        '/production/shift-config/extruder',
      ],
      [
        '/production/thermo',
        '/production/thermo-tests',
        '/production/pallets',
        '/production/shift-config/thermo',
      ],
      ['/production/recycler', '/production/shift-config/recycler'],
    ]);
  });

  it('gives Quality a section of its own, after Production', () => {
    // Section 19.65: Quality Control is no line's, so it is not under Production.
    const headings = navigation.map((group) => group.heading);
    expect(headings.indexOf('nav.quality')).toBe(headings.indexOf('nav.production') + 1);
    const quality = navigation.find((group) => group.heading === 'nav.quality');
    expect(quality?.sections).toHaveLength(1);
    expect(quality?.sections[0]?.heading).toBeNull();
    expect(quality?.sections[0]?.items.map((item) => item.path)).toEqual(['/quality']);
  });

  it('puts Dispatch under Operations', () => {
    const operations = navigation.find((group) => group.heading === 'nav.operations');

    expect(operations?.items.map((item) => item.path)).toContain('/production/dispatch');
    expect(production?.items.map((item) => item.path)).not.toContain(
      '/production/dispatch',
    );
  });
});

describe('Quality Control (section 19.46)', () => {
  it('opens to the quality controller, the supervisor and the administrator, and no line operator', () => {
    for (const role of [
      RoleNames.QualityController,
      RoleNames.Supervisor,
      RoleNames.Administrator,
    ] as const) {
      expect(guardAllows('/quality', role)).toBe(true);
    }

    for (const role of [
      RoleNames.ThermoOperator,
      RoleNames.ExtruderOperator,
      RoleNames.RecyclerOperator,
    ] as const) {
      expect(guardAllows('/quality', role)).toBe(false);
    }

    // And Master Data's weight ranges stay the administrator's.
    expect(guardAllows('/master-data', RoleNames.QualityController)).toBe(false);
  });
});
