import type { ScriptableContext } from 'chart.js';

export function hatchedBar(color: string, direction: 'diagonal' | 'horizontal' = 'diagonal') {
  const fills = new WeakMap<CanvasRenderingContext2D, CanvasPattern>();
  return ({ chart: { ctx } }: ScriptableContext<'bar'>) => {
    const existing = fills.get(ctx);
    if (existing) return existing;
    const tile = ctx.canvas.ownerDocument.createElement('canvas');
    tile.width = tile.height = 8;
    const ink = tile.getContext('2d');
    if (!ink) return color;
    ink.fillStyle = color;
    ink.fillRect(0, 0, 8, 8);
    ink.strokeStyle = '#1c1837';
    ink.lineWidth = 1.5;
    ink.beginPath();
    if (direction === 'horizontal') {
      ink.moveTo(0, 4);
      ink.lineTo(8, 4);
    } else {
      ink.moveTo(-2, 2);
      ink.lineTo(2, -2);
      ink.moveTo(-2, 10);
      ink.lineTo(10, -2);
      ink.moveTo(6, 10);
      ink.lineTo(10, 6);
    }
    ink.stroke();
    const fill = ctx.createPattern(tile, 'repeat');
    if (!fill) return color;
    fills.set(ctx, fill);
    return fill;
  };
}
