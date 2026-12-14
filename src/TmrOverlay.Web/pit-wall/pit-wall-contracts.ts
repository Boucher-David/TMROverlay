// Compiled from src/TmrOverlay.Web/pit-wall/pit-wall-contracts.ts with npm run build:web.

type PitWallJsonObject = Record<string, unknown>;

interface PitWallBatch {
  model: PitWallJsonObject | null;
  panels: PitWallJsonObject;
  generatedAtUtc: string | undefined;
  telemetrySequence: number | undefined;
  captureDiagnostics: boolean;
}

interface PitWallPanelSize {
  columns: number;
  rows: number;
}

interface PitWallLayoutItem extends PitWallPanelSize {
  id: string;
}

interface PitWallLayoutProfile {
  name: string;
  panels: PitWallLayoutItem[];
}

interface PitWallStoredLayout {
  layoutId: string | null;
  layout: PitWallLayoutItem[] | null;
  profiles: PitWallLayoutProfile[];
}

interface PitWallLayoutBounds {
  workspaceColumns: number;
  workspaceMinimumRows: number;
  workspaceMaximumRows: number;
}

function isPitWallObject(value: unknown): value is PitWallJsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function readPitWallBatch(value: unknown): PitWallBatch {
  if (!isPitWallObject(value)) throw new TypeError('Invalid Pit Wall model response');

  return {
    model: isPitWallObject(value.model) ? value.model : null,
    panels: isPitWallObject(value.panels) ? value.panels : {},
    generatedAtUtc: typeof value.generatedAtUtc === 'string' ? value.generatedAtUtc : undefined,
    telemetrySequence: typeof value.telemetrySequence === 'number' ? value.telemetrySequence : undefined,
    captureDiagnostics: value.captureDiagnostics === true
  };
}

function readPitWallStoredLayout(
  raw: string | null,
  version: number,
  sizes: ReadonlyMap<string, PitWallPanelSize>,
  bounds: PitWallLayoutBounds
): PitWallStoredLayout | null {
  if (raw === null) return null;
  const state: unknown = JSON.parse(raw);
  if (!isPitWallObject(state) || state.version !== version) return null;

  const profiles: PitWallLayoutProfile[] = [];
  const savedProfiles: unknown[] = Array.isArray(state.profiles) ? state.profiles.slice(0, 24) : [];
  for (const profile of savedProfiles) {
    if (!isPitWallObject(profile) || typeof profile.name !== 'string') continue;
    const name = profile.name.trim().slice(0, 48);
    const panels = readPitWallLayoutItems(profile.panels, sizes, bounds);
    if (name && panels) profiles.push({ name, panels });
  }

  return {
    layoutId: typeof state.layoutId === 'string' ? state.layoutId : null,
    layout: readPitWallLayoutItems(state.layout, sizes, bounds),
    profiles
  };
}

function readPitWallLayoutItems(
  value: unknown,
  sizes: ReadonlyMap<string, PitWallPanelSize>,
  bounds: PitWallLayoutBounds
): PitWallLayoutItem[] | null {
  if (!Array.isArray(value)) return null;
  const seen = new Set<string>();
  const layout: PitWallLayoutItem[] = [];
  for (const item of value as unknown[]) {
    if (!isPitWallObject(item) || typeof item.id !== 'string' || seen.has(item.id)) continue;
    const base = sizes.get(item.id);
    if (!base) continue;
    seen.add(item.id);
    layout.push({
      id: item.id,
      columns: clampPitWallSize(item.columns, 3, bounds.workspaceColumns, base.columns),
      rows: clampPitWallSize(item.rows, bounds.workspaceMinimumRows, bounds.workspaceMaximumRows, base.rows)
    });
  }
  return layout;
}

function clampPitWallSize(value: unknown, minimum: number, maximum: number, fallback: number): number {
  return typeof value === 'number' && Number.isInteger(value)
    ? Math.min(maximum, Math.max(minimum, value))
    : fallback;
}
