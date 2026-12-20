// Side-by-side lanes for overlapping blocks in one doctor column (cluster + greedy).

export function layoutLanes<T extends { id: number; start: number; duration: number }>(items: readonly T[]): Map<number, { lane: number; lanes: number }> {
  const out = new Map<number, { lane: number; lanes: number }>();
  let cluster: T[] = [];
  let clusterEnd = -1;
  const flush = () => {
    const ends: number[] = [];
    for (const a of cluster) {
      let lane = ends.findIndex((end) => end <= a.start);
      if (lane < 0) { lane = ends.length; ends.push(0); }
      ends[lane] = a.start + a.duration;
      out.set(a.id, { lane, lanes: 0 });
    }
    for (const a of cluster) out.get(a.id)!.lanes = ends.length;
    cluster = [];
    clusterEnd = -1;
  };
  const sorted = [...items].sort((x, y) => x.start - y.start || (y.start + y.duration) - (x.start + x.duration));
  for (const a of sorted) {
    if (cluster.length && a.start >= clusterEnd) flush();
    cluster.push(a);
    clusterEnd = Math.max(clusterEnd, a.start + a.duration);
  }
  if (cluster.length) flush();
  return out;
}
