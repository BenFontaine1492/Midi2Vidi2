// Same sums as VideoCombiner.GridSize / FitTile on the server, to show the size of the video before rendering.

export function gridSize(count: number) {
  const columns = Math.ceil(Math.sqrt(Math.max(1, count)));
  const rows = Math.max(1, Math.ceil(count / columns));
  return { columns, rows };
}

/** The tile size (never larger than the given one) at which the grid fits a 16:9 box maxHeight high. 0 = no limit. */
export function fitTile(count: number, width: number, height: number, maxHeight: number) {
  if (maxHeight <= 0) return { width, height };
  const { columns, rows } = gridSize(count);
  const maxWidth = Math.floor(maxHeight * 16 / 9);
  const scale = Math.min(1, maxWidth / (columns * width), maxHeight / (rows * height));
  return {
    width: Math.max(2, Math.floor(Math.floor(width * scale) / 2) * 2),
    height: Math.max(2, Math.floor(Math.floor(height * scale) / 2) * 2),
  };
}

export interface VideoLayout { columns: number; rows: number; tileWidth: number; tileHeight: number; width: number; height: number }

/**
 * The size of a rendered video: one tile per shown track. A preview renders its tiles small from the start; a
 * full video keeps the recording's size, and a split screen is scaled to fit maxSplitHeight.
 */
export function videoLayout(count: number, sourceWidth: number, sourceHeight: number, maxSplitHeight: number, previewHeight: number | null): VideoLayout {
  const evenWidth = Math.floor(sourceWidth / 2) * 2;
  const evenHeight = Math.floor(sourceHeight / 2) * 2;
  let tile = { width: evenWidth, height: evenHeight };
  let combineLimit = maxSplitHeight;
  if (previewHeight !== null && previewHeight > 0) {
    tile = fitTile(Math.max(1, count), sourceWidth, sourceHeight, previewHeight);
    combineLimit = maxSplitHeight > 0 ? Math.min(maxSplitHeight, previewHeight) : previewHeight;
  }
  if (count >= 2) tile = fitTile(count, tile.width, tile.height, combineLimit);
  const { columns, rows } = count >= 2 ? gridSize(count) : { columns: 1, rows: 1 };
  return { columns, rows, tileWidth: tile.width, tileHeight: tile.height, width: columns * tile.width, height: rows * tile.height };
}
