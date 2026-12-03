// The server clamps a list request to Query:MaxLimit (default 100), so 100 is the largest page worth asking for.
export const TREE_PAGE_SIZE = 100
// A tree relation loads every row of its target for the picker; past this many rows it stops and says so.
export const TREE_NODE_CAP = 1000
// The ids of one label lookup, which is one `_in` filter and one page.
export const LABEL_BATCH_SIZE = 100

export function chunk<T>(items: readonly T[], size: number): T[][] {
  return Array.from({ length: Math.ceil(items.length / size) }, (_, i) => items.slice(i * size, (i + 1) * size))
}
