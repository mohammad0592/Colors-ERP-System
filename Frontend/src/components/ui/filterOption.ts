/** One thing to choose in a filter. */
export interface FilterOption {
  value: string;
  label: string;
}

/** The name of what is chosen, for saying which filters are on. */
export function chosenLabel(options: FilterOption[], value: string): string {
  return options.find((option) => option.value === value)?.label ?? value;
}

/** A choice the server sends, as a filter offers it. */
export function asOption({ id, name }: { id: number; name: string }): FilterOption {
  return { value: String(id), label: name };
}
