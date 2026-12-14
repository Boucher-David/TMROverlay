"use strict";
// Compiled from src/TmrOverlay.Web/pit-wall/pit-wall-contracts.ts with npm run build:web.
function isPitWallObject(value) {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
}
function readPitWallBatch(value) {
    if (!isPitWallObject(value))
        throw new TypeError('Invalid Pit Wall model response');
    return {
        model: isPitWallObject(value.model) ? value.model : null,
        panels: isPitWallObject(value.panels) ? value.panels : {},
        generatedAtUtc: typeof value.generatedAtUtc === 'string' ? value.generatedAtUtc : undefined,
        telemetrySequence: typeof value.telemetrySequence === 'number' ? value.telemetrySequence : undefined,
        captureDiagnostics: value.captureDiagnostics === true
    };
}
function readPitWallStoredLayout(raw, version, sizes, bounds) {
    if (raw === null)
        return null;
    const state = JSON.parse(raw);
    if (!isPitWallObject(state) || state.version !== version)
        return null;
    const profiles = [];
    const savedProfiles = Array.isArray(state.profiles) ? state.profiles.slice(0, 24) : [];
    for (const profile of savedProfiles) {
        if (!isPitWallObject(profile) || typeof profile.name !== 'string')
            continue;
        const name = profile.name.trim().slice(0, 48);
        const panels = readPitWallLayoutItems(profile.panels, sizes, bounds);
        if (name && panels)
            profiles.push({ name, panels });
    }
    return {
        layoutId: typeof state.layoutId === 'string' ? state.layoutId : null,
        layout: readPitWallLayoutItems(state.layout, sizes, bounds),
        profiles
    };
}
function readPitWallLayoutItems(value, sizes, bounds) {
    if (!Array.isArray(value))
        return null;
    const seen = new Set();
    const layout = [];
    for (const item of value) {
        if (!isPitWallObject(item) || typeof item.id !== 'string' || seen.has(item.id))
            continue;
        const base = sizes.get(item.id);
        if (!base)
            continue;
        seen.add(item.id);
        layout.push({
            id: item.id,
            columns: clampPitWallSize(item.columns, 3, bounds.workspaceColumns, base.columns),
            rows: clampPitWallSize(item.rows, bounds.workspaceMinimumRows, bounds.workspaceMaximumRows, base.rows)
        });
    }
    return layout;
}
function clampPitWallSize(value, minimum, maximum, fallback) {
    return typeof value === 'number' && Number.isInteger(value)
        ? Math.min(maximum, Math.max(minimum, value))
        : fallback;
}
