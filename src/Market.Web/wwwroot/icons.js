const icons = {
  Checkout:'M2 3h3l3 13h11l3-10H6M9 20h.1m9 0h.1 M9 19a1 1 0 1 0 .1 0m9 0a1 1 0 1 0 .1 0',
  Inventory:'m12 2 10 5.5v10L12 23 2 17.5v-10L12 2M2 7.5l10 5.6 10-5.6M12 13v10M7 5l10 5.5',
  Receipts:'M5 21V3l3 1.5L12 3l4 1.5L19 3v18l-3-1.5-4 1.5-4-1.5Z M9 9h6m-6 4h6',
  Reports:'M4 3v17h17M9 15v-4m5 4V5m5 10V8',
  Suppliers:'M2 17V5h13v12H8m7-9h4l3 5v4h-2m-5 0h1M8 17a2 2 0 1 1-4 0 2 2 0 1 1 4 0m12 0a2 2 0 1 1-4 0 2 2 0 1 1 4 0',
  Team:'M15 21v-2a5 5 0 0 0-5-5H7a5 5 0 0 0-5 5v2M12.5 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0M16 3a4 4 0 0 1 0 8m2 3q4 1 4 6',
  Backups:'M3 6v12a9 4 0 1 0 18 0V6A9 4 0 1 0 3 6a9 4 0 1 0 18 0M3 12a9 4 0 1 0 18 0',
  store:'M4 11v10h16V11M4 3h16l2 6q-2 5-5 1-3 4-5 0-3 4-5 0-3 4-5-1ZM10 21v-6h4v6',
  search:'M18 10a8 8 0 1 1-16 0 8 8 0 1 1 16 0Zm-2 6 6 6',
  barcode:'M3 7V3h4m10 0h4v4M3 17v4h4m10 0h4v-4M6 8v8m4-8v8m3-8v8m5-8v8',
  plus:'M5 12h14M12 5v14', minus:'M5 12h14', close:'m5 5 14 14M5 19 19 5',
  logout:'M9 4H3v16h6m-1-8h14m-5-5 5 5-5 5',
  arrow:'M4 12h16m-6-6 6 6-6 6',check:'M4 12l5 5L20 6',
  trash:'M3 6h18M9 6V3h6v3M5 6l1 15h12l1-15m-9 4v7m4-7v7',
  print:'M6 8V3h12v5M6 17H2V8h20v9h-4m-12-4h12v8H6Z',
  cash:'M2 5h20v14H2Zm13 7a3 3 0 1 0-6 0 3 3 0 1 0 6 0M5 12h.1m13.8 0h.1',
  basket:'M2 10h20l-3 10H5ZM6 10l4-7m8 7-4-7m-4 11v2m4-2v2',
  edit:'m4 15 12-12 5 5L9 20l-6 1Zm10-10 5 5',
  shield:'M12 2L3 6v5q0 7 9 11 9-4 9-11V6ZM8 12l3 3 5-6'
};
export const icon = (name,size=19) => `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${icons[name]}"/></svg>`;
