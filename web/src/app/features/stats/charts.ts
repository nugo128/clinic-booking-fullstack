// Inline SVG chart geometry (no library) Components render the shapes; this file only does maths.
export interface ColumnBar { x: number; y: number; w: number; h: number; cx: number; path: string; value: number; label: string; title: string; hi: boolean; hitX: number; hitW: number }
export interface ColumnChart { w: number; h: number; baseY: number; plotTop: number; plotH: number; guides: number[]; bars: ColumnBar[] }

function topRoundedBar(x: number, y: number, w: number, h: number, r: number): string {
  const rr = Math.min(r, w / 2, h);
  return `M${x},${y + h}V${y + rr}Q${x},${y} ${x + rr},${y}H${x + w - rr}Q${x + w},${y} ${x + w},${y + rr}V${y + h}Z`;
}

export function columnChart(w: number, items: { label: string; value: number; title: string }[], highlight: number | null): ColumnChart {
  const plot = w < 500 ? 168 : 200, top = 22, bottom = 26, left = 4, right = 4;
  const H = plot + top + bottom;
  const max = Math.max(1, ...items.map((i) => i.value));
  const band = (w - left - right) / items.length;
  const bw = +Math.min(40, band * 0.6).toFixed(1);
  const bars = items.map((it, i) => {
    const bh = Math.round((it.value / max) * plot);
    const x = +(left + band * i + (band - bw) / 2).toFixed(1);
    const y = H - bottom - bh;
    return {
      x, y, w: bw, h: bh, cx: +(x + bw / 2).toFixed(1), path: bh > 0 ? topRoundedBar(x, y, bw, bh, 4) : '',
      value: it.value, label: it.label, title: it.title, hi: highlight !== null && it.value === highlight,
      hitX: +(left + band * i).toFixed(1), hitW: +band.toFixed(1)
    };
  });
  // Faint guides at half and full scale.
  const guides = [0.5, 1].map((f) => Math.round(H - bottom - plot * f) + 0.5);
  return { w, h: H, baseY: H - bottom + 0.5, plotTop: top - 20, plotH: plot + 20, guides, bars };
}

export interface RevenueRow { name: string; doneLabel: string; projLabel: string; title: string; y: number; by: number; pw: number; dw: number }
export interface RevenueChart { w: number; h: number; x0: number; stacked: boolean; rowH: number; barH: number; rows: RevenueRow[] }

export function revenueChart(w: number, items: { name: string; done: number; projected: number; doneLabel: string; projLabel: string }[]): RevenueChart {
  const stacked = w < 520;
  const nameW = stacked ? 0 : 168;
  const valW = 128;
  const rowH = stacked ? 46 : 28;
  const barH = 14;
  const max = Math.max(1, ...items.map((x) => x.projected));
  const x0 = nameW + 0.5;
  const span = w - x0 - valW;
  const rows = items.map((it, i) => {
    const y = i * rowH;
    return {
      name: it.name, doneLabel: it.doneLabel, projLabel: it.projLabel,
      title: `${it.name}: done ${it.doneLabel} of ${it.projLabel} projected`,
      y, by: stacked ? y + 24.5 : y + (rowH - barH) / 2 + 0.5,
      pw: Math.max(2, Math.round((it.projected / max) * span)), dw: Math.round((it.done / max) * span)
    };
  });
  return { w, h: items.length * rowH + 2, x0, stacked, rowH, barH, rows };
}
