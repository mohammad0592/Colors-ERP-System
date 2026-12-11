import { apiRequest } from '../../lib/apiClient';

/**
 * Types and calls for the master data lists, mirroring the C# records in
 * Colors.Application.Features.MasterData. A field renamed on the server becomes a
 * build error here, not an undefined on a tablet.
 */

export interface LookupDto {
  id: number;
  name: string;
  isActive: boolean;
  /**
   * False as soon as anything references the row. The screen hides the delete
   * button rather than offering one that always fails — only the server knows
   * what points at a row.
   */
  canDelete: boolean;
}

export interface ProductionLineDto extends LookupDto {
  /**
   * True only for the thermo line. It decides whether the shift report asks for
   * forming speed, feed distance and cycle time — the extruder has no such settings.
   */
  recordsMachineSettings: boolean;
  /**
   * What the line does. Every screen filters on these: where a batch may start, where a
   * roll may be formed, and which line appears on an issue ticket.
   */
  makesRolls: boolean;
  formsBags: boolean;
  takesRawMaterial: boolean;
}

/**
 * Something the factory makes — and the mould it comes off, since the mould is what
 * shapes it. The roll names its product at the extruder, and the bags are that product.
 */
export interface ProductDto extends LookupDto {
  productTypeId: number;
  productTypeName: string;
  /** The main recipe its rolls are made to. Null only on a product from before this. */
  recipeFamilyId: number | null;
  recipeFamilyName: string | null;
  /** Follows the main recipe; shown, never typed in. */
  isAbsorbent: boolean;
  /** 500 for a plate, 250 for a meal box or clamshell. */
  piecesPerBag: number;
  /** Two for a plate — its big bag holds two small ones inside. One for a box. */
  smallBagsPerBag: number;
  bagsPerPallet: number;
  /**
   * The thickness a roll for this product should come out at, in mm (section 19.1).
   * Either end may be missing — "more than 3 mm" has no top — and both usually are.
   */
  minThickness: number | null;
  maxThickness: number | null;
  /** Printed on the bag's label under the English name (section 19.33). */
  arabicName: string | null;
}

export interface SaveProduct {
  name: string;
  productTypeId: number;
  /** Which main recipe its rolls are made to. Whether it is absorbent follows from it. */
  recipeFamilyId: number;
  piecesPerBag: number;
  smallBagsPerBag: number;
  bagsPerPallet: number;
  minThickness: number | null;
  maxThickness: number | null;
  arabicName: string | null;
}

export interface MaterialCategoryDto extends LookupDto {
  /**
   * Whether its materials go out on an issue ticket. True for raw material only —
   * packaging is counted at the end of the shift, from what was produced.
   */
  issuedOnTickets: boolean;
}

export interface UnitDto extends LookupDto {
  symbol: string;
}

export interface ColorDto extends LookupDto {
  /** One capital letter used inside every roll code: W, G, Y, B. */
  code: string;
}

export interface ShiftDto extends LookupDto {
  /** "HH:mm" */
  startTime: string;
  endTime: string;
}

export interface MaterialPackagingDto {
  id: number;
  unitId: number;
  unitName: string;
  quantityInBaseUnit: number;
  isDefaultReceiving: boolean;
}

export interface MaterialDto {
  id: number;
  code: string;
  name: string;
  categoryId: number;
  categoryName: string;
  baseUnitId: number;
  baseUnitName: string;
  baseUnitSymbol: string;
  minQuantity: number;
  unitWeight: number | null;
  notes: string | null;
  isActive: boolean;
  canDelete: boolean;
  packagings: MaterialPackagingDto[];
  /** Packing that goes out by its weight, the bags; other packing by its count (19.39). */
  weighedWhenIssued: boolean;
  /** The name in Arabic; `name` is the English one (section 19.50). */
  arabicName: string | null;
}

export interface SaveMaterialPackaging {
  unitId: number;
  quantityInBaseUnit: number;
  isDefaultReceiving: boolean;
}

export interface SaveMaterial {
  code: string;
  name: string;
  categoryId: number;
  baseUnitId: number;
  minQuantity: number;
  unitWeight: number | null;
  notes: string | null;
  packagings: SaveMaterialPackaging[];
  weighedWhenIssued: boolean;
  arabicName: string | null;
}

/** The four endpoints every list shares. TSave is the body POST and PUT expect. */
export interface CrudClient<TDto, TSave> {
  list: (includeInactive?: boolean) => Promise<TDto[]>;
  create: (body: TSave) => Promise<TDto>;
  update: (id: number, body: TSave) => Promise<TDto>;
  setActive: (id: number, isActive: boolean) => Promise<TDto>;
  /** Allowed only while nothing references the row (specification section 4). */
  remove: (id: number) => Promise<undefined>;
}

function crudFor<TDto, TSave>(base: string): CrudClient<TDto, TSave> {
  return {
    list: (includeInactive = false) =>
      apiRequest<TDto[]>(`${base}?includeInactive=${String(includeInactive)}`),
    create: (body) => apiRequest<TDto>(base, { method: 'POST', body }),
    update: (id, body) =>
      apiRequest<TDto>(`${base}/${String(id)}`, { method: 'PUT', body }),
    setActive: (id, isActive) =>
      apiRequest<TDto>(`${base}/${String(id)}/active`, {
        method: 'PUT',
        body: { isActive },
      }),
    remove: (id) => apiRequest<undefined>(`${base}/${String(id)}`, { method: 'DELETE' }),
  };
}

export const productionLinesApi = crudFor<
  ProductionLineDto,
  {
    name: string;
    recordsMachineSettings: boolean;
    makesRolls: boolean;
    formsBags: boolean;
    takesRawMaterial: boolean;
  }
>('/api/production-lines');
export const shiftsApi = crudFor<
  ShiftDto,
  { name: string; startTime: string; endTime: string }
>('/api/shifts');
export const unitsApi = crudFor<UnitDto, { name: string; symbol: string }>('/api/units');
export const materialCategoriesApi = crudFor<
  MaterialCategoryDto,
  { name: string; issuedOnTickets: boolean }
>('/api/material-categories');
export const colorsApi = crudFor<ColorDto, { name: string; code: string }>('/api/colors');
export const productsApi = crudFor<ProductDto, SaveProduct>('/api/products');
export const productTypesApi = crudFor<LookupDto, { name: string }>('/api/product-types');
export const materialsApi = crudFor<MaterialDto, SaveMaterial>('/api/materials');

/**
 * One of the factory's product codes — printed on every bag of a product in a colour
 * (specification section 19.25). No colour means every colour, as the burger boxes have.
 */
export interface ProductCodeDto {
  id: number;
  productId: number;
  productName: string;
  colorId: number | null;
  colorName: string | null;
  code: string;
}

export interface SaveProductCode {
  productId: number;
  colorId: number | null;
  code: string;
}

export const productCodesApi = {
  list: (): Promise<ProductCodeDto[]> =>
    apiRequest<ProductCodeDto[]>('/api/product-codes'),
  create: (body: SaveProductCode): Promise<ProductCodeDto> =>
    apiRequest<ProductCodeDto>('/api/product-codes', { method: 'POST', body }),
  update: (id: number, body: SaveProductCode): Promise<ProductCodeDto> =>
    apiRequest<ProductCodeDto>(`/api/product-codes/${String(id)}`, {
      method: 'PUT',
      body,
    }),
  remove: (id: number): Promise<undefined> =>
    apiRequest<undefined>(`/api/product-codes/${String(id)}`, { method: 'DELETE' }),
};

/** The factory's general code for a kind of roll — a main recipe in a colour (19.55). */
export interface RollGeneralCodeDto {
  id: number;
  recipeFamilyId: number;
  recipeFamilyName: string;
  colorId: number;
  colorName: string;
  code: string;
  arabicName: string | null;
}

export interface SaveRollGeneralCode {
  recipeFamilyId: number;
  colorId: number;
  code: string;
  arabicName: string | null;
}

export const rollCodesApi = {
  list: (): Promise<RollGeneralCodeDto[]> =>
    apiRequest<RollGeneralCodeDto[]>('/api/roll-codes'),
  create: (body: SaveRollGeneralCode): Promise<RollGeneralCodeDto> =>
    apiRequest<RollGeneralCodeDto>('/api/roll-codes', { method: 'POST', body }),
  update: (id: number, body: SaveRollGeneralCode): Promise<RollGeneralCodeDto> =>
    apiRequest<RollGeneralCodeDto>(`/api/roll-codes/${String(id)}`, {
      method: 'PUT',
      body,
    }),
  remove: (id: number): Promise<undefined> =>
    apiRequest<undefined>(`/api/roll-codes/${String(id)}`, { method: 'DELETE' }),
};

/** One material in a roll formula (section 19.52). */
export interface RollFormulaIngredientDto {
  materialId: number;
  materialCode: string;
  materialName: string;
  /** A mixture material's share of the mixture; or kg added per 100 kg of mixture. */
  percentage: number;
  /** Added on top of the mixture — the talc — rather than part of it. */
  addedOnTop: boolean;
  /** Part of the resin: the GPPS, and recycled material standing in for some of it. */
  isResin: boolean;
  /** Recycled material, taken from containers of the formula's own colour (19.48). */
  isRecycled: boolean;
}

/** One version of the formula of a main recipe in a colour (section 19.52). */
export interface RollFormulaDto {
  id: number;
  recipeFamilyId: number;
  recipeFamilyName: string;
  recipeFamilyCode: string;
  isAbsorbent: boolean;
  colorId: number;
  colorName: string;
  versionNumber: number;
  isCurrent: boolean;
  createdByName: string;
  createdAt: string;
  notes: string | null;
  ingredients: RollFormulaIngredientDto[];
}

export interface SaveRollFormula {
  recipeFamilyId: number;
  colorId: number;
  notes: string | null;
  ingredients: {
    materialId: number;
    percentage: number;
    addedOnTop: boolean;
    isResin: boolean;
  }[];
}

export const rollFormulasApi = {
  /** The current formula of every main recipe in every colour that has one. */
  current: (): Promise<RollFormulaDto[]> =>
    apiRequest<RollFormulaDto[]>('/api/roll-formulas'),

  /** Every version of one main recipe in one colour, newest first. */
  history: (recipeFamilyId: number, colorId: number): Promise<RollFormulaDto[]> =>
    apiRequest<RollFormulaDto[]>(
      `/api/roll-formulas/history?recipeFamilyId=${String(recipeFamilyId)}&colorId=${String(colorId)}`,
    ),

  /** Writes a new version; the current one is kept, retired. */
  save: (body: SaveRollFormula): Promise<RollFormulaDto> =>
    apiRequest<RollFormulaDto>('/api/roll-formulas', { method: 'POST', body }),
};
