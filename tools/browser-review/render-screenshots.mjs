#!/usr/bin/env node
import { chromium } from '@playwright/test';
import { spawn } from 'node:child_process';
import {
  existsSync,
  mkdirSync,
  readFileSync,
  rmSync,
  statSync,
  writeFileSync
} from 'node:fs';
import { createHash } from 'node:crypto';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  browserOverlayPages,
  overlayGeometry,
  renderOverlayHtml
} from '../../tests/browser-overlays/browserOverlayAssets.js';

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const browserChannel = process.env.TMR_PLAYWRIGHT_CHANNEL || undefined;
const overlayPages = browserOverlayPages();
const geometry = overlayGeometry();
const gapGraphGeometry = geometry.gapGraph || {};
const flagsGeometry = geometry.flags || {};
const overlaySizesGeometry = geometry.overlaySizes || {};
const canvasOverlayGeometry = geometry.canvasOverlays || {};
const settingsGeometry = geometry.settingsGeometry || {};
const overlayIds = overlayPages.map((page) => page.page.id);
const overlayPagesById = new Map(overlayPages.map((page) => [page.page.id, page]));
const headerChromeOverlayIds = new Set([
  'standings',
  'relative',
  'fuel-calculator',
  'gap-to-leader',
  'session-weather',
  'pit-service'
]);
const footerChromeOverlayIds = headerChromeOverlayIds;
const v102EvidenceByOverlay = new Map([
  ['standings', ['V102-004', 'V102-008', 'V102-016', 'V102-020', 'V102-023', 'V102-027', 'V102-031', 'V102-049']],
  ['relative', ['V102-005', 'V102-008', 'V102-013', 'V102-014', 'V102-016', 'V102-019', 'V102-020', 'V102-027', 'V102-031']],
  ['fuel-calculator', ['V102-006', 'V102-008', 'V102-027', 'V102-031']],
  ['session-weather', ['V102-007', 'V102-008', 'V102-027', 'V102-031']],
  ['pit-service', ['V102-008', 'V102-009', 'V102-011', 'V102-027', 'V102-031']],
  ['gap-to-leader', ['V102-017', 'V102-018', 'V102-021', 'V102-024', 'V102-025', 'V102-026', 'V102-027', 'V102-029', 'V102-031', 'V102-040']],
  ['input-state', ['V102-008', 'V102-031', 'V102-043']],
  ['car-radar', ['V102-031', 'V102-047']],
  ['track-map', ['V102-012', 'V102-031', 'V102-044']],
  ['flags', ['V102-031', 'V102-042', 'V102-048']],
  ['garage-cover', ['V102-008', 'V102-015', 'V102-031']],
  ['stream-chat', ['V102-031', 'V102-050']]
]);
const v102EvidenceByFixture = new Map([
  ['chrome-off', ['V102-008']],
  ['rightmost-evidence', ['V102-020']],
  ['rows-2', ['V102-014', 'V102-016']],
  ['input-no-content', ['V102-008']],
  ['input-min-scale', ['V102-043']],
  ['flags-all-kinds', ['V102-042', 'V102-048']],
  ['flags-six-kinds', ['V102-042', 'V102-048']],
  ['flags-race-start-pseudo', ['V102-042', 'V102-048']],
  ['flags-practice-pseudo-suppressed', ['V102-042', 'V102-048']],
  ['flags-practice-local-yellow', ['V102-042', 'V102-048']],
  ['circle-fallback', ['V102-012', 'V102-044']]
]);
const v102EvidenceBySettingsTab = new Map([
  ['general', ['V102-001', 'V102-002', 'V102-008', 'V102-032', 'V102-040', 'V102-046']],
  ['support', ['V102-010', 'V102-011', 'V102-022', 'V102-032', 'V102-035', 'V102-036', 'V102-038', 'V102-040', 'V102-046']],
  ['error-logging', ['V102-010', 'V102-011', 'V102-022', 'V102-032', 'V102-035', 'V102-036', 'V102-038', 'V102-040', 'V102-046']]
]);
const configuredCanvasOverlaySizes = new Map([
  ['car-radar', {
    width: geometryNumber(canvasOverlayGeometry.carRadarWidth, overlaySizesGeometry.carRadarWidth, 300),
    height: geometryNumber(canvasOverlayGeometry.carRadarHeight, overlaySizesGeometry.carRadarHeight, 300)
  }],
  ['track-map', {
    width: geometryNumber(canvasOverlayGeometry.trackMapWidth, overlaySizesGeometry.trackMapWidth, 360),
    height: geometryNumber(canvasOverlayGeometry.trackMapHeight, overlaySizesGeometry.trackMapHeight, 360)
  }],
  ['flags', {
    width: geometryNumber(overlaySizesGeometry.flagsWidth, 270),
    height: geometryNumber(overlaySizesGeometry.flagsHeight, 128)
  }]
]);
const configuredCanvasCaptureBackdrop = {
  kind: 'solid-color',
  color: '#14191d',
  colorRgb: 'rgb(20, 25, 29)',
  scope: 'configured-canvas-screenshot-only'
};
const previewModes = ['practice', 'qualifying', 'race'];
const bridgeWorkbenchScreenshotCases = [
  ['current-sector', 'active-team-live'],
  ['decoder-rejection', 'malformed-cbor'],
  ['aged-receipt', 'stale-publication']
];
const bridgeBrowserSimulationScreenshotCases = [
  ['current-remote', 'current-remote'],
  ['held-remote', 'held-remote'],
  ['terminal-tombstone', 'tombstone'],
  ['sequence-rejection-retains-prior', 'sequence-rejection']
];
const nonHappyPathOverlayVariants = [
  { overlayId: 'fuel-calculator', slug: 'waiting', query: 'fixture=fuel-waiting' },
  { overlayId: 'fuel-calculator', slug: 'calculating', query: 'fixture=fuel-calculating' },
  { overlayId: 'fuel-calculator', slug: 'plan-off', query: 'fixture=fuel-plan-off' },
  { overlayId: 'fuel-calculator', slug: 'fuel-off', query: 'fixture=fuel-fuel-off' },
  { overlayId: 'fuel-calculator', slug: 'stint-targets-off', query: 'fixture=fuel-stint-targets-off' },
  { overlayId: 'fuel-calculator', slug: 'race-information-off', query: 'fixture=fuel-race-information-off' },
  { overlayId: 'fuel-calculator', slug: 'no-data', query: 'fixture=fuel-no-data' },
  { overlayId: 'standings', slug: 'penalties', query: 'fixture=standings-penalties' },
  { overlayId: 'standings', slug: 'penalties-missing', query: 'fixture=standings-penalties-missing' },
  { overlayId: 'standings', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'standings', slug: 'one-class', query: 'fixture=standings-one-class' },
  { overlayId: 'standings', slug: 'two-class', query: 'fixture=standings-two-class' },
  { overlayId: 'standings', slug: 'three-class', query: 'fixture=standings-three-class' },
  { overlayId: 'standings', slug: 'no-pit', query: 'fixture=standings-no-pit' },
  { overlayId: 'standings', slug: 'driver-only', query: 'fixture=standings-driver-only' },
  { overlayId: 'standings', slug: 'class-separators-off', query: 'fixture=standings-class-separators-off' },
  { overlayId: 'standings', slug: 'focused-class-only', query: 'fixture=standings-focused-class-only' },
  { overlayId: 'standings', slug: 'starting-grid', query: 'fixture=standings-starting-grid' },
  { overlayId: 'standings', slug: 'no-content', query: 'fixture=standings-no-content' },
  { overlayId: 'standings', slug: 'content-off-chrome-on', query: 'fixture=standings-content-off-chrome-on' },
  { overlayId: 'standings', slug: 'no-results-chrome-on', query: 'fixture=standings-no-results-chrome-on' },
  { overlayId: 'standings', slug: 'header-footer-empty', query: 'fixture=standings-header-footer-empty' },
  { overlayId: 'standings', slug: 'zero-default-timing', query: 'fixture=standings-zero-default-timing' },
  { overlayId: 'standings', slug: 'min-scale', query: 'fixture=standings-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'relative', slug: 'penalties', query: 'fixture=relative-penalties' },
  { overlayId: 'relative', slug: 'penalties-missing', query: 'fixture=relative-penalties-missing' },
  { overlayId: 'relative', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'relative', slug: 'rightmost-evidence', query: 'fixture=rightmost-evidence' },
  { overlayId: 'relative', slug: 'driver-only', query: 'fixture=relative-driver-only' },
  { overlayId: 'relative', slug: 'position-driver', query: 'fixture=relative-position-driver' },
  { overlayId: 'relative', slug: 'rows-2', query: 'fixture=relative-rows-2' },
  { overlayId: 'relative', slug: 'empty-rows', query: 'fixture=relative-empty-rows' },
  { overlayId: 'relative', slug: 'no-content', query: 'fixture=relative-no-content' },
  { overlayId: 'relative', slug: 'min-scale', query: 'fixture=relative-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'fuel-calculator', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'fuel-calculator', slug: 'min-scale', query: 'fixture=fuel-calculator-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'gap-to-leader', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'gap-to-leader', slug: 'min-scale', query: 'fixture=gap-to-leader-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'session-weather', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'session-weather', slug: 'min-scale', query: 'fixture=session-weather-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'pit-service', slug: 'chrome-off', query: 'fixture=chrome-off' },
  { overlayId: 'pit-service', slug: 'min-scale', query: 'fixture=pit-service-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'session-weather', slug: 'missing', query: 'fixture=session-weather-missing' },
  { overlayId: 'session-weather', slug: 'session-off', query: 'fixture=session-weather-session-off' },
  { overlayId: 'session-weather', slug: 'weather-off', query: 'fixture=session-weather-weather-off' },
  { overlayId: 'session-weather', slug: 'no-data', query: 'fixture=session-weather-no-data' },
  { overlayId: 'pit-service', slug: 'idle', query: 'fixture=pit-service-idle' },
  { overlayId: 'pit-service', slug: 'session-off', query: 'fixture=pit-service-session-off' },
  { overlayId: 'pit-service', slug: 'signal-off', query: 'fixture=pit-service-signal-off' },
  { overlayId: 'pit-service', slug: 'service-off', query: 'fixture=pit-service-service-off' },
  { overlayId: 'pit-service', slug: 'grid-only', query: 'fixture=pit-service-grid-only' },
  { overlayId: 'pit-service', slug: 'tire-analysis-off', query: 'fixture=pit-service-tire-analysis-off' },
  { overlayId: 'pit-service', slug: 'no-data', query: 'fixture=pit-service-no-data' },
  { overlayId: 'input-state', slug: 'mock-data', query: 'fixture=input-state-mock-data' },
  { overlayId: 'input-state', slug: 'graph-only', query: 'fixture=input-graph-only' },
  { overlayId: 'input-state', slug: 'rail-only', query: 'fixture=input-rail-only' },
  { overlayId: 'input-state', slug: 'waiting', query: 'fixture=input-waiting' },
  { overlayId: 'input-state', slug: 'no-data', query: 'fixture=input-no-data' },
  { overlayId: 'input-state', slug: 'no-content', query: 'fixture=input-no-content' },
  { overlayId: 'input-state', slug: 'min-scale', query: 'fixture=input-min-scale', viewport: { width: 328, height: 172 }, minScale: 0.6 },
  { overlayId: 'car-radar', slug: 'left', query: 'fixture=car-radar-left' },
  { overlayId: 'car-radar', slug: 'right', query: 'fixture=car-radar-right' },
  { overlayId: 'car-radar', slug: 'both-sides', query: 'fixture=car-radar-both-sides' },
  { overlayId: 'car-radar', slug: 'clear', query: 'fixture=car-radar-clear' },
  { overlayId: 'car-radar', slug: 'side-no-placement', query: 'fixture=car-radar-side-no-placement' },
  { overlayId: 'car-radar', slug: 'min-scale', query: 'fixture=car-radar-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'gap-to-leader', slug: 'no-cars', query: 'fixture=gap-no-cars' },
  { overlayId: 'gap-to-leader', slug: 'long-tail-real-data', query: 'fixture=gap-long-tail-real-data' },
  { overlayId: 'gap-to-leader', slug: 'pit-window-real-data', query: 'fixture=gap-pit-window-real-data' },
  { overlayId: 'gap-to-leader', slug: 'threat-capture-shaped', query: 'fixture=gap-threat-capture-shaped' },
  { overlayId: 'gap-to-leader', slug: 'endurance-domain-capture-shaped', query: 'fixture=gap-endurance-domain-capture-shaped' },
  { overlayId: 'gap-to-leader', slug: 'tire-trend-off', query: 'fixture=gap-tire-trend-off' },
  { overlayId: 'gap-to-leader', slug: 'trend-off', query: 'fixture=gap-trend-off' },
  { overlayId: 'gap-to-leader', slug: 'graph-off', query: 'fixture=gap-graph-off' },
  { overlayId: 'track-map', slug: 'track-penalties', query: 'fixture=track-map-track-penalties' },
  { overlayId: 'track-map', slug: 'track-pit-rejoin', query: 'fixture=track-map-track-pit-rejoin' },
  { overlayId: 'track-map', slug: 'track-pit-rejoin-missing', query: 'fixture=track-map-track-pit-rejoin-missing' },
  { overlayId: 'track-map', slug: 'rings-penalties', query: 'fixture=track-map-rings-penalties' },
  { overlayId: 'track-map', slug: 'rows-penalties', query: 'fixture=track-map-rows-penalties' },
  { overlayId: 'track-map', slug: 'track-penalties-missing', query: 'fixture=track-map-track-penalties-missing' },
  { overlayId: 'track-map', slug: 'no-markers', query: 'fixture=track-map-no-markers' },
  { overlayId: 'track-map', slug: 'rings', query: 'fixture=track-map-rings' },
  { overlayId: 'track-map', slug: 'rows', query: 'fixture=track-map-rows' },
  { overlayId: 'track-map', slug: 'rings-waiting', query: 'fixture=track-map-rings-waiting' },
  { overlayId: 'track-map', slug: 'focus-practice-real-data', query: 'fixture=track-map-focus-practice-real-data' },
  { overlayId: 'track-map', slug: 'player-focus-class-color', query: 'fixture=track-map-player-focus-class-color' },
  { overlayId: 'track-map', slug: 'min-scale', query: 'fixture=track-map-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'flags', slug: 'all-kinds', query: 'fixture=flags-all-kinds' },
  { overlayId: 'flags', slug: 'six-kinds', query: 'fixture=flags-six-kinds' },
  { overlayId: 'flags', slug: 'race-start-pseudo', query: 'fixture=flags-race-start-pseudo' },
  { overlayId: 'flags', slug: 'practice-pseudo-suppressed', query: 'fixture=flags-practice-pseudo-suppressed', previewMode: 'practice' },
  { overlayId: 'flags', slug: 'practice-local-yellow', query: 'fixture=flags-practice-local-yellow', previewMode: 'practice' },
  { overlayId: 'flags', slug: 'min-scale', query: 'fixture=flags-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'garage-cover', slug: 'hidden', query: 'fixture=garage-hidden' },
  { overlayId: 'garage-cover', slug: 'garage-visible', query: 'fixture=garage-visible' },
  { overlayId: 'garage-cover', slug: 'stale', query: 'fixture=garage-stale' },
  { overlayId: 'garage-cover', slug: 'disconnected', query: 'fixture=garage-disconnected' },
  { overlayId: 'garage-cover', slug: 'min-scale', query: 'fixture=garage-visible-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'stream-chat', slug: 'min-scale', query: 'fixture=stream-chat-min-scale', minScale: 0.6, scaleTransform: 0.6 },
  { overlayId: 'stream-chat', slug: 'twitch-rich', query: 'fixture=stream-chat-twitch-rich' },
  { overlayId: 'stream-chat', slug: 'streamlabs-configured', query: 'fixture=stream-chat-streamlabs-configured' }
];

const settingsGeometryMatrixRoles = new Set([
  'settings-shell',
  'settings-titlebar',
  'settings-drag-zone',
  'settings-body',
  'settings-sidebar',
  'settings-sidebar-tab',
  'settings-content',
  'settings-content-header',
  'settings-content-body',
  'settings-region-tabs',
  'settings-region-segment',
  'settings-section',
  'settings-panel',
  'settings-panel-title',
  'settings-field-row',
  'settings-field-label',
  'settings-field-value',
  'settings-button',
  'settings-toggle',
  'settings-check',
  'settings-stepper',
  'settings-slider',
  'settings-textbox',
  'settings-segmented',
  'settings-segment-choice',
  'settings-choice',
  'settings-button-row',
  'settings-preview-summary',
  'settings-preview-stage',
  'settings-preview-image',
  'settings-matrix',
  'settings-matrix-row',
  'settings-matrix-cell'
]);

const installerGeometryMatrixRoles = new Set([
  'installer-window',
  'installer-titlebar',
  'installer-body',
  'installer-splash',
  'installer-banner',
  'installer-content',
  'installer-maintenance-option',
  'installer-cancel-body',
  'installer-cancel-footer',
  'installer-information-icon',
  'installer-heading',
  'installer-text',
  'installer-footer',
  'installer-button'
]);

const args = parseArgs(process.argv.slice(2));
const outputRoot = resolve(repoRoot, args.output || defaultOutputFor(args.surface));
const port = args.port || Number.parseInt(process.env.TMR_BROWSER_SCREENSHOT_PORT || '5199', 10);
const baseUrl = stripTrailingSlash(args.baseUrl || `http://127.0.0.1:${port}`);
const settleMilliseconds = args.settleMilliseconds ?? 350;
const screenshotUnitSystem = normalizeUnitSystem(process.env.TMR_REVIEW_UNIT_SYSTEM || process.env.TMR_UNIT_SYSTEM || 'Metric');
let serverProcess = null;

try {
  if (!args.baseUrl) {
    serverProcess = startReviewServer(port);
  }

  await waitForServer(`${baseUrl}${serverProbePath(args.surface)}`);
  rmSync(outputRoot, { recursive: true, force: true });
  mkdirSync(outputRoot, { recursive: true });

  const browser = await chromium.launch(browserChannel ? { channel: browserChannel } : {});
  const context = await browser.newContext({
    viewport: { width: 1280, height: 760 },
    deviceScaleFactor: 1
  });
  const page = await context.newPage();
  const manifest = [];

  for (const route of args.pitWallReplay ? pitWallReplayRoutes() : screenshotRoutes(args.surface)) {
    await captureRoute(page, route, manifest);
  }

  await browser.close();
  writeFileSync(
    join(outputRoot, 'manifest.json'),
    `${JSON.stringify({
      generatedAtUtc: new Date().toISOString(),
      baseUrl,
      surfaceMode: args.surface,
      unitSystem: screenshotUnitSystem,
      screenshots: manifest
    }, null, 2)}\n`);
  console.log(`Wrote ${manifest.length} ${args.surface} screenshots to ${outputRoot}`);
} finally {
  if (serverProcess) {
    serverProcess.kill('SIGTERM');
  }
}

function pitWallReplayRoutes() {
  const query = new URLSearchParams({ preview: 'race', fixture: 'production-model-replay' });
  if (args.frame !== null) query.set('frame', args.frame);
  return ['timing', 'race-analysis', 'track-maps', 'competitor-strategy'].map(layout => {
    query.set('layout', layout);
    return overlayRoute(webOverlayScreenshotPath('localhost-overlays', 'pit-wall', `live-${layout}`),
      `/overlays/pit-wall?${query}`, {
        surface: 'localhost-overlay', overlayId: 'pit-wall',
        previewMode: 'race', fixtureVariant: 'production-model-replay', viewport: { width: 1280, height: 1280 }
      });
  });
}

function screenshotRoutes(surface) {
  const routes = [];
  if (surface === 'browser-review' || surface === 'all') {
    routes.push(
      settingsRoute(settingsAppScreenshotPath('general'), '/review/app', { tab: 'general', region: 'general' }),
      settingsRoute(settingsAppScreenshotPath('update-disabled'), '/review/app?update=disabled', { tab: 'general', region: 'general', updateStatus: 'disabled' }),
      settingsRoute(settingsAppScreenshotPath('update-not-installed'), '/review/app?update=not-installed', { tab: 'general', region: 'general', updateStatus: 'not-installed' }),
      settingsRoute(settingsAppScreenshotPath('update-idle'), '/review/app?update=idle', { tab: 'general', region: 'general', updateStatus: 'idle' }),
      settingsRoute(settingsAppScreenshotPath('update-up-to-date'), '/review/app?update=up-to-date', { tab: 'general', region: 'general', updateStatus: 'up-to-date' }),
      settingsRoute(settingsAppScreenshotPath('update-available'), '/review/app?update=available', { tab: 'general', region: 'general', updateStatus: 'available' }),
      settingsRoute(settingsAppScreenshotPath('update-checking'), '/review/app?update=checking', { tab: 'general', region: 'general', updateStatus: 'checking' }),
      settingsRoute(settingsAppScreenshotPath('update-downloading'), '/review/app?update=downloading', { tab: 'general', region: 'general', updateStatus: 'downloading' }),
      settingsRoute(settingsAppScreenshotPath('update-pending-restart'), '/review/app?update=pending-restart', { tab: 'general', region: 'general', updateStatus: 'pending-restart' }),
      settingsRoute(settingsAppScreenshotPath('update-applying'), '/review/app?update=applying', { tab: 'general', region: 'general', updateStatus: 'applying' }),
      settingsRoute(settingsAppScreenshotPath('update-failed'), '/review/app?update=failed', { tab: 'general', region: 'general', updateStatus: 'failed' }),
      settingsRoute(settingsTabScreenshotPath('support', 'diagnostics'), '/review/app?tab=support', { tab: 'support', region: 'general' }),
      settingsRoute(settingsTabScreenshotPath('support'), '/review/app?tab=support', { tab: 'support', region: 'general', pathAlias: 'windows-settings-support' }),
      settingsRoute(settingsTabScreenshotPath('pit-wall'), '/review/app?tab=pit-wall', { tab: 'pit-wall', region: 'general' }),
      settingsRoute(settingsTabScreenshotPath('overlay-bridge'), '/review/app?tab=overlay-bridge', { tab: 'overlay-bridge', region: 'general', comparisonMode: 'browser-review-settings-vs-native-code-path', comparisonLimit: 'Windows-native screenshot requires a Windows run' }),
      settingsRoute(settingsTabScreenshotPath('input-state'), '/review/app?tab=input-state', { tab: 'input-state', overlayId: 'input-state', region: 'general', pathAlias: 'windows-settings-inputs' }),
      settingsRoute(settingsTabScreenshotPath('input-state', 'content'), '/review/app?tab=input-state&region=content', { tab: 'input-state', overlayId: 'input-state', region: 'content', pathAlias: 'windows-settings-inputs-content' }),
      ...settingsComponentRoutes(),
      installerReviewRoute('review-installer/welcome.png', '/review/installer?menu=welcome', { menuId: 'welcome' }),
      installerReviewRoute('review-installer/installer-page-02.png', '/review/installer?menu=installer-page-02', { menuId: 'installer-page-02' }),
      installerReviewRoute('review-installer/ready-to-install.png', '/review/installer?menu=ready-to-install', { menuId: 'ready-to-install' }),
      installerReviewRoute('review-installer/cancel-confirm.png', '/review/installer?menu=cancel-confirm', { menuId: 'cancel-confirm' }),
      ...previewModes.map((mode) =>
        settingsRoute(
          settingsAppScreenshotPath(`preview-${mode}`),
          `/review/app?preview=${encodeURIComponent(mode)}`,
          { tab: 'general', region: 'general', previewMode: mode }))
    );
    routes.push(...bridgeWorkbenchScreenshotCases.map(([slug, caseId]) =>
      bridgeWorkbenchRoute(`bridge-workbench/${slug}.png`, caseId)));
    routes.push(...bridgeBrowserSimulationScreenshotCases.map(([slug, caseId]) =>
      bridgeBrowserSimulationRoute(`bridge-browser-simulation/${slug}.png`, caseId)));

    for (const overlayId of overlayIds.filter(id => id !== 'pit-wall')) {
      for (const region of regionsForOverlay(overlayId)) {
        const suffix = region === 'general' ? '' : `-${region}`;
        routes.push(settingsRoute(
          settingsTabScreenshotPath(overlayId, region),
          `/review/app?tab=${encodeURIComponent(overlayId)}${region === 'general' ? '' : `&region=${encodeURIComponent(region)}`}`,
          { tab: overlayId, overlayId, region }));
      }
    }
  }

  for (const overlayId of overlayIds) {
    if (overlayId === 'pit-wall') {
      const viewport = { width: geometry.pitWall.sourceWidth, height: geometry.pitWall.sourceHeight };
      const cases = [
        { surface: 'browser-review', prefix: 'browser-overlays', route: '/review/overlays/pit-wall' },
        { surface: 'localhost', prefix: 'localhost-overlays', route: '/overlays/pit-wall' }
      ];
      for (const target of cases.filter(item => surface === 'all' || surface === item.surface)) {
        for (const slug of ['default', 'spectator', 'delayed', 'waiting', 'tire-decision', 'analysis-layout', 'competitors', 'competitors-waiting']) {
          const previewMode = slug.endsWith('waiting') ? 'off' : 'race';
          const query = new URLSearchParams({ preview: previewMode });
          if (slug !== 'default') query.set('fixture', slug);
          if (slug === 'analysis-layout') query.set('layout', 'race-analysis');
          else if (slug.startsWith('competitors')) query.set('layout', 'competitor-strategy');
          else if (target.surface === 'localhost') query.set('view', 'obs');
          routes.push(overlayRoute(
            webOverlayScreenshotPath(target.prefix, overlayId, slug),
            `${target.route}?${query}`,
            { surface: target.surface === 'localhost' ? 'localhost-overlay' : 'browser-review-overlay',
              overlayId, previewMode, fixtureVariant: slug === 'default' ? null : slug,
              viewport: slug === 'analysis-layout' ? { width: 1280, height: 1280 } : viewport }));
        }
      }
      continue;
    }
    if (surface === 'browser-review' || surface === 'all') {
      routes.push(overlayRoute(
        webOverlayScreenshotPath('browser-overlays', overlayId, 'default'),
        withPreview(`/review/overlays/${encodeURIComponent(overlayId)}`, 'race'),
        { surface: 'browser-review-overlay', overlayId, previewMode: 'race' }));
      if (overlayId === 'track-map') {
        routes.push(overlayRoute(
          webOverlayScreenshotPath('browser-overlays', 'track-map', 'fallback'),
          `${withPreview('/review/overlays/track-map', 'race')}&trackMap=fallback`,
          { surface: 'browser-review-overlay', overlayId, previewMode: 'race', fixtureVariant: 'circle-fallback' }));
      }
      for (const variant of nonHappyPathOverlayVariants.filter((item) => item.overlayId === overlayId)) {
        const variantPreviewMode = variant.previewMode || 'race';
        routes.push(overlayRoute(
          webOverlayScreenshotPath('browser-overlays', overlayId, variant.slug),
          `${withPreview(`/review/overlays/${encodeURIComponent(overlayId)}`, variantPreviewMode)}&${variant.query}`,
          { surface: 'browser-review-overlay', overlayId, previewMode: variantPreviewMode, fixtureVariant: variant.slug, minBytes: variantMinBytes(variant), viewport: variant.viewport, minScale: variant.minScale || null, scaleTransform: variant.scaleTransform || null, exactClip: variant.scaleTransform ? true : null }));
      }
    }
    if (surface === 'localhost' || surface === 'all') {
      routes.push(overlayRoute(
        webOverlayScreenshotPath('localhost-overlays', overlayId, 'default'),
        withPreview(`/overlays/${encodeURIComponent(overlayId)}`, 'race'),
        { surface: 'localhost-overlay', overlayId, previewMode: 'race' }));
      if (overlayId === 'track-map') {
        routes.push(overlayRoute(
          webOverlayScreenshotPath('localhost-overlays', 'track-map', 'fallback'),
          `${withPreview('/overlays/track-map', 'race')}&trackMap=fallback`,
          { surface: 'localhost-overlay', overlayId, previewMode: 'race', fixtureVariant: 'circle-fallback' }));
      }
      for (const variant of nonHappyPathOverlayVariants.filter((item) => item.overlayId === overlayId)) {
        const variantPreviewMode = variant.previewMode || 'race';
        routes.push(overlayRoute(
          webOverlayScreenshotPath('localhost-overlays', overlayId, variant.slug),
          `${withPreview(`/overlays/${encodeURIComponent(overlayId)}`, variantPreviewMode)}&${variant.query}`,
          { surface: 'localhost-overlay', overlayId, previewMode: variantPreviewMode, fixtureVariant: variant.slug, minBytes: variantMinBytes(variant), viewport: variant.viewport, minScale: variant.minScale || null, scaleTransform: variant.scaleTransform || null, exactClip: variant.scaleTransform ? true : null }));
      }
      for (const alias of localhostAliasesForOverlay(overlayId)) {
        routes.push(overlayRoute(
          webOverlayAliasScreenshotPath('localhost-overlays', overlayId, aliasSlug(alias), 'default'),
          withPreview(alias, 'race'),
          { surface: 'localhost-overlay', overlayId, previewMode: 'race', routeAlias: alias }));
      }
    }
    for (const mode of previewModesForOverlay(overlayId)) {
      if (surface === 'browser-review' || surface === 'all') {
        routes.push(overlayRoute(
          webOverlayScreenshotPath('browser-overlays', overlayId, mode),
          withPreview(`/review/overlays/${encodeURIComponent(overlayId)}`, mode),
          { surface: 'browser-review-overlay', overlayId, previewMode: mode, minBytes: previewMinBytes(overlayId, mode) }));
      }
      if (surface === 'localhost' || surface === 'all') {
        routes.push(overlayRoute(
          webOverlayScreenshotPath('localhost-overlays', overlayId, mode),
          withPreview(`/overlays/${encodeURIComponent(overlayId)}`, mode),
          { surface: 'localhost-overlay', overlayId, previewMode: mode, minBytes: previewMinBytes(overlayId, mode) }));
        for (const alias of localhostAliasesForOverlay(overlayId)) {
          routes.push(overlayRoute(
            webOverlayAliasScreenshotPath('localhost-overlays', overlayId, aliasSlug(alias), mode),
            withPreview(alias, mode),
            { surface: 'localhost-overlay', overlayId, previewMode: mode, routeAlias: alias, minBytes: previewMinBytes(overlayId, mode) }));
        }
      }
    }
  }

  return routes;
}

function settingsAppScreenshotPath(name) {
  return `settings/app/${name}.png`;
}

function settingsTabScreenshotPath(tab, region = 'general') {
  const fileName = region === 'general' ? 'general' : region;
  return `settings/${tab}/${fileName}.png`;
}

function webOverlayScreenshotPath(prefix, overlayId, slug) {
  return `${prefix}/${overlayId}/${slug}.png`;
}

function webOverlayAliasScreenshotPath(prefix, overlayId, alias, slug) {
  return `${prefix}/${overlayId}/alias-${alias}${slug === 'default' ? '' : `-${slug}`}.png`;
}

function withPreview(urlPath, mode) {
  return `${urlPath}${urlPath.includes('?') ? '&' : '?'}preview=${encodeURIComponent(mode)}`;
}

function regionsForOverlay(overlayId) {
  if (['garage-cover', 'car-radar'].includes(overlayId)) {
    return ['general', 'preview'];
  }
  if (overlayId === 'stream-chat') {
    return ['general', 'content', 'twitch'];
  }
  return [
    'general',
    ...(overlayId === 'car-radar' ? [] : ['content']),
    ...(headerChromeOverlayIds.has(overlayId) ? ['header'] : []),
    ...(footerChromeOverlayIds.has(overlayId) ? ['footer'] : [])
  ];
}

function previewModesForOverlay(overlayId) {
  return overlayId === 'gap-to-leader' ? ['race'] : previewModes;
}

function localhostAliasesForOverlay(overlayId) {
  return overlayPagesById.get(overlayId)?.aliases || [];
}

function aliasSlug(alias) {
  const slug = String(alias || '')
    .split('/')
    .filter(Boolean)
    .pop();
  return String(slug || 'alias')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '') || 'alias';
}

function variantMinBytes(variant) {
  const key = `${variant.overlayId}/${variant.slug}`;
  if ([
    'input-state/no-content',
    'input-state/no-data',
    'fuel-calculator/waiting',
    'fuel-calculator/no-data',
    'standings/no-content',
    'relative/no-content',
    'gap-to-leader/no-cars',
    'session-weather/no-data',
    'pit-service/no-data'
  ].includes(key)) {
    return 100;
  }

  if ([
    'input-state/waiting',
    'car-radar/clear',
    'car-radar/side-no-placement',
    'track-map/no-markers'
  ].includes(key)) {
    return 500;
  }

  return 1_000;
}

function previewMinBytes(overlayId, mode) {
  if (overlayId === 'relative' && mode === 'qualifying') {
    return 100;
  }

  return 1_000;
}

function settingsRoute(relativePath, urlPath, metadata = {}) {
  return {
    relativePath,
    urlPath,
    selector: '#settings-app',
    viewport: { width: 1280, height: 760 },
    minBytes: 10_000,
    omitBackground: true,
    surface: 'browser-review-settings',
    renderer: 'settings-general.html',
    sourceContract: 'src/TmrOverlay.App/Overlays/BrowserSources/Assets/templates/settings-general.html',
    ...metadata
  };
}

function settingsComponentRoutes() {
  const route = (fileName, urlPath, clip, metadata = {}) =>
    settingsComponentRoute(`components/settings/${fileName}.png`, urlPath, clip, metadata);
  const futureRoute = (fileName, urlPath, clip, metadata = {}) =>
    settingsFutureComponentRoute(`components/settings-future/${fileName}.png`, urlPath, clip, metadata);
  const value = (key, fallback) => {
    const number = Number(settingsGeometry[key]);
    return Number.isFinite(number) ? number : fallback;
  };
  const panelX = value('panelX', 262);
  const panelNoRegionsY = value('panelNoRegionsY', 178);
  const panelWithRegionsY = value('panelWithRegionsY', 236);
  const panelSmallWidth = value('panelSmallWidth', 392);
  const panelMediumWidth = value('panelMediumWidth', 414);
  const panelWideWidth = value('panelWideWidth', 834);
  const gridGap = value('generalGridGap', 28);
  const regionShellY = panelWithRegionsY - value('regionSegmentMarginBottom', 28) - value('regionSegmentShellHeight', 42);

  return [
    route('sidebar-tabs', '/review/app', { x: value('sidebarX', 20), y: value('sidebarY', 80), width: value('sidebarWidth', 190), height: value('sidebarHeight', 506) }, { tab: 'general', region: 'general' }),
    route('region-tabs', '/review/app?tab=relative', {
      x: panelX - value('regionSegmentPadding', 6),
      y: regionShellY - value('regionTabsCropTopInset', 4),
      width: panelMediumWidth + value('regionSegmentPadding', 6),
      height: value('regionSegmentShellHeight', 42) + value('regionTabsCropExtraHeight', 10)
    }, { tab: 'relative', overlayId: 'relative', region: 'general' }),
    route('unit-choice', '/review/app', { x: panelX, y: panelNoRegionsY, width: value('unitsPanelWidth', 392), height: value('unitsPanelHeight', 132) }, { tab: 'general', region: 'general' }),
    route('overlay-controls', '/review/app?tab=relative', { x: panelX, y: panelWithRegionsY, width: panelSmallWidth, height: value('overlayControlsPanelHeight', 266) }, { tab: 'relative', overlayId: 'relative', region: 'general' }),
    route('content-matrix', '/review/app?tab=relative&region=content', { x: panelX, y: panelWithRegionsY, width: value('contentMatrixWidth', 834), height: value('contentMatrixPreviewHeight', 222) }, { tab: 'relative', overlayId: 'relative', region: 'content' }),
    route('chat-inputs', '/review/app?tab=stream-chat&region=content', { x: panelX, y: panelWithRegionsY, width: value('chatInputsWidth', 650), height: value('chatInputsHeight', 204) }, { tab: 'stream-chat', overlayId: 'stream-chat', region: 'content' }),
    route('support-buttons', '/review/app?tab=support', { x: panelX, y: panelNoRegionsY, width: panelWideWidth, height: value('supportPanelHeight', 278) }, { tab: 'support', region: 'general' }),
    futureRoute('visibility-context', '/review/app?component=visibility-context', { x: panelX, y: panelNoRegionsY, width: panelSmallWidth, height: value('overlayControlsPanelHeight', 266) }, { tab: 'general', region: 'general', reviewComponent: 'visibility-context' }),
    route('browser-source', '/review/app?tab=relative', { x: panelX + panelSmallWidth + gridGap, y: panelWithRegionsY, width: value('browserSourcePanelWidth', 414), height: value('browserSourcePanelHeight', 132) }, { tab: 'relative', overlayId: 'relative', region: 'general' })
  ];
}

function settingsComponentRoute(relativePath, urlPath, clip, metadata = {}) {
  return settingsRoute(relativePath, urlPath, {
    ...metadata,
    clip,
    minBytes: 1_000,
    captureMode: 'settings-component-crop',
    surface: 'browser-review-settings-component',
    comparisonMode: 'browser-review-settings-component-vs-windows-settings-component',
    comparisonLimit: 'same-design-coordinate-crop'
  });
}

function settingsFutureComponentRoute(relativePath, urlPath, clip, metadata = {}) {
  return settingsRoute(relativePath, urlPath, {
    ...metadata,
    clip,
    minBytes: 1_000,
    captureMode: 'settings-future-component-crop',
    surface: 'browser-review-settings-future-component',
    comparisonMode: 'browser-review-only-future-settings-component',
    comparisonLimit: 'review-only-unwired-preview'
  });
}

function isSettingsComponentRoute(route) {
  return route.surface === 'browser-review-settings-component'
    || route.surface === 'browser-review-settings-future-component';
}

function overlayRoute(relativePath, urlPath, metadata = {}) {
  const { viewport, ...metadataWithoutViewport } = metadata;
  const configuredCanvasSize = configuredCanvasOverlaySizeForRoute(metadata);
  const garageCoverRoute = metadata.overlayId === 'garage-cover';
  return {
    relativePath,
    urlPath,
    selector: '.overlay',
    viewport: viewport || configuredCanvasSize || { width: 1440, height: 900 },
    minBytes: 1_000,
    renderer: 'browser-overlay-assets',
    moduleAsset: metadata.overlayId ? `src/TmrOverlay.App/Overlays/BrowserSources/Assets/modules/${metadata.overlayId}.js` : null,
    sourceContract: 'src/TmrOverlay.App/Overlays/BrowserSources/BrowserOverlayModelFactory.cs',
    captureMode: configuredCanvasSize ? 'configured-browser-source-canvas' : 'cropped-overlay-element',
    configuredOverlaySize: configuredCanvasSize || null,
    comparisonMode: configuredCanvasSize ? 'browser-localhost-configured-canvas-vs-native-overlay-window' : null,
    comparisonLimit: null,
    compositingMode: garageCoverRoute ? 'transparent-browser-source' : configuredCanvasSize ? 'solid-review-backdrop' : null,
    captureBackdrop: garageCoverRoute ? null : configuredCanvasSize ? configuredCanvasCaptureBackdrop : null,
    omitBackground: garageCoverRoute ? true : null,
    minScale: metadata.minScale || null,
    ...metadataWithoutViewport
  };
}

function configuredCanvasOverlaySizeForRoute(metadata = {}) {
  if (metadata.overlayId === 'flags') {
    return flagsConfiguredSizeForRoute(metadata.previewMode, metadata.fixtureVariant);
  }

  return metadata.overlayId ? configuredCanvasOverlaySizes.get(metadata.overlayId) : null;
}

function flagsConfiguredSizeForRoute(previewMode = 'race', fixtureVariant = null) {
  const normalizedFixture = String(fixtureVariant || '').trim().toLowerCase();
  const normalizedPreview = String(previewMode || '').trim().toLowerCase();
  const count = {
    'all-kinds': 10,
    'six-kinds': 6,
    'race-start-pseudo': 2,
    'practice-pseudo-suppressed': 1,
    'practice-local-yellow': 2,
    'min-scale': 3
  }[normalizedFixture]
    ?? (normalizedPreview === 'race' ? 3 : 1);
  return flagsSizeForDisplayedFlagCount(count);
}

function flagsSizeForDisplayedFlagCount(count) {
  const minimumWidth = geometryNumber(flagsGeometry.minimumWidth, 180);
  const minimumHeight = geometryNumber(flagsGeometry.minimumHeight, 96);
  if (count <= 1) {
    return { width: minimumWidth, height: minimumHeight };
  }

  const { columns, rows } = flagsGridForCount(count);
  const padding = geometryNumber(flagsGeometry.outerPadding, 8);
  const gap = geometryNumber(flagsGeometry.cellGap, 8);
  const defaultWidth = geometryNumber(overlaySizesGeometry.flagsWidth, 270);
  const defaultHeight = geometryNumber(overlaySizesGeometry.flagsHeight, 128);
  const defaultCellWidth = (defaultWidth - 2 * padding - gap) / 2;
  const defaultCellHeight = (defaultHeight - 2 * padding - gap) / 2;
  const width = Math.round(columns * defaultCellWidth + Math.max(0, columns - 1) * gap + 2 * padding);
  const height = Math.round(rows * defaultCellHeight + Math.max(0, rows - 1) * gap + 2 * padding);
  return {
    width: Math.max(minimumWidth, Math.min(geometryNumber(flagsGeometry.maximumWidth, 960), width)),
    height: Math.max(minimumHeight, Math.min(geometryNumber(flagsGeometry.maximumHeight, 420), height))
  };
}

function flagsGridForCount(count) {
  if (count <= 1) return { columns: 1, rows: 1 };
  if (count <= geometryNumber(flagsGeometry.gridTwoCountMaximum, 2)) return { columns: 2, rows: 1 };
  if (count <= geometryNumber(flagsGeometry.gridFourCountMaximum, 4)) return { columns: 2, rows: 2 };
  if (count <= geometryNumber(flagsGeometry.gridSixCountMaximum, 6)) return { columns: 3, rows: 2 };
  const columns = geometryNumber(flagsGeometry.gridMaximumColumns, 4);
  return { columns, rows: Math.ceil(count / columns) };
}

function installerReviewRoute(relativePath, urlPath, metadata = {}) {
  return {
    relativePath,
    urlPath,
    selector: '.installer-window',
    viewport: { width: 900, height: 620 },
    minBytes: 1_000,
    exactClip: true,
    surface: 'browser-review-installer',
    renderer: 'installer-review.html',
    sourceContract: 'src/TmrOverlay.App/Overlays/BrowserSources/Assets/templates/installer-review.html',
    moduleAsset: 'src/TmrOverlay.App/Overlays/BrowserSources/Assets/styles/installer-review.css',
    ...metadata
  };
}

function bridgeWorkbenchRoute(relativePath, caseId) {
  return {
    relativePath,
    urlPath: `/review/bridge/workbench?case=${encodeURIComponent(caseId)}`,
    selector: '[data-workbench-surface="offline-fixture-evidence"]',
    viewport: { width: 1280, height: 960 },
    minBytes: 10_000,
    surface: 'browser-review-bridge-workbench',
    renderer: 'overlay-bridge-offline-workbench',
    sourceContract: 'tools/browser-review/bridge-workbench/fixtures.mjs',
    moduleAsset: 'tools/browser-review/bridge-workbench/render.mjs',
    fixtureVariant: caseId,
    captureMode: 'developer-only-offline-fixture-workbench',
    comparisonMode: 'browser-only-developer-evidence',
    comparisonLimit: 'No localhost/OBS or Windows-native runtime exists because this is not a product surface.'
  };
}

function bridgeBrowserSimulationRoute(relativePath, caseId) {
  return {
    relativePath,
    urlPath: '/review/bridge/local/receiver',
    selector: '[data-bridge-browser-simulation="receiver"]',
    viewport: { width: 960, height: 840 },
    minBytes: 8_000,
    surface: 'browser-review-bridge-browser-simulation',
    renderer: 'overlay-bridge-browser-only-simulation',
    sourceContract: 'tools/browser-review/bridge-browser-simulation/fixtures.mjs',
    moduleAsset: 'tools/browser-review/bridge-browser-simulation/render.mjs',
    fixtureVariant: caseId,
    captureMode: 'developer-only-browser-to-browser-fixture-simulation',
    comparisonMode: 'browser-only-developer-evidence',
    comparisonLimit: 'No localhost/OBS or Windows-native runtime exists because this is not a product surface.',
    browserSimulationCaseId: caseId
  };
}

async function captureRoute(page, route, manifest) {
  await page.setViewportSize(route.viewport);
  const url = `${baseUrl}${route.urlPath}`;
  if (route.browserSimulationCaseId) {
    await primeBridgeBrowserSimulation(page, route.browserSimulationCaseId, url);
  } else {
    await page.goto(url, { waitUntil: 'domcontentloaded' });
  }
  const element = page.locator(route.selector).first();
  await element.waitFor({ state: 'visible', timeout: 5_000 });
  if (route.tab === 'car-radar' && route.region === 'preview') {
    await page.frameLocator('.radar-settings-preview').locator('.radar-v2 svg').waitFor({ state: 'visible' });
  }
  if (route.overlayId === 'pit-wall' && ['race-analysis', 'track-maps'].includes(new URL(url).searchParams.get('layout'))) {
    await page.locator('[data-pit-wall-board][data-panels-ready="true"]').waitFor({ state: 'visible' });
  }
  await page.waitForTimeout(settleMilliseconds);
  await injectCaptureTransform(page, route);
  const model = await readOverlayModel(route);
  const dom = await readDomDiagnostics(element);
  const runtimeAssets = await readRuntimeAssetEvidence(page, route);
  const bridgeWorkbenchEvidence = await readBridgeWorkbenchEvidence(page, route);
  const bridgeBrowserSimulationEvidence = await readBridgeBrowserSimulationEvidence(page, route);
  const pitWallEvidence = route.overlayId === 'pit-wall' ? await readPitWallEvidence(page) : null;

  const screenshotPath = join(outputRoot, route.relativePath);
  mkdirSync(dirname(screenshotPath), { recursive: true });
  const exactClip = route.exactClip === true
    ? await exactElementClip(element, dom.layout?.root)
    : route.clip
      ? await elementRelativeClip(element, route.clip)
    : null;
  const removeCaptureBackdrop = await injectCaptureBackdrop(page, route);
  const screenshotOptions = {
    path: screenshotPath,
    animations: 'disabled',
    ...(route.omitBackground === true ? { omitBackground: true } : {})
  };
  try {
    if (exactClip) {
      await page.screenshot({
        ...screenshotOptions,
        clip: exactClip
      });
    } else {
      await element.screenshot(screenshotOptions);
    }
  } finally {
    if (removeCaptureBackdrop) {
      await removeCaptureBackdrop();
    }
  }

  const artifact = inspectPng(screenshotPath, route.minBytes);
  manifest.push({
    path: route.relativePath,
    url: route.urlPath,
    selector: route.selector,
    surface: route.surface,
    renderer: route.renderer,
    sourceContract: route.sourceContract,
    moduleAsset: route.moduleAsset || null,
    captureMode: route.captureMode || null,
    cropBounds: route.clip || null,
    configuredOverlaySize: route.configuredOverlaySize || null,
    minScale: route.minScale || null,
    comparisonMode: route.comparisonMode || null,
    comparisonLimit: route.comparisonLimit || null,
    compositingMode: route.compositingMode || null,
    captureBackdrop: route.captureBackdrop || null,
    scaleTransform: route.scaleTransform || null,
    overlayId: route.overlayId || null,
    title: stringOrNull(model?.title),
    tab: route.tab || null,
    region: route.region || null,
    activeRegion: dom.activeRegion,
    routeAlias: route.routeAlias || null,
    fixtureVariant: route.fixtureVariant || null,
    previewMode: route.previewMode || null,
    updateStatus: route.updateStatus || null,
    unitSystem: route.unitSystem || screenshotUnitSystem,
    menuId: route.menuId || null,
    status: stringOrNull(model?.status),
    source: stringOrNull(model?.source),
    bodyKind: stringOrNull(model?.bodyKind),
    shouldRender: booleanOrNull(model?.shouldRender),
    headerItems: modelHeaderItems(model),
    footerItems: Array.isArray(model?.footerItems) ? model.footerItems : [],
    effectiveSettings: model?.effectiveSettings || null,
    rowCount: modelRowCount(model, dom.layout),
    metricCount: arrayLength(model?.metrics) + arrayLength(model?.metricSections) + arrayLength(model?.gridSections),
    flagCount: arrayLength(model?.flags?.flags),
    radarShouldRender: booleanOrNull(model?.carRadar?.renderModel?.shouldRender),
    trackMapMarkerCount: arrayLength(model?.trackMap?.renderModel?.markers || model?.trackMap?.markers),
    textSample: dom.textSample,
    contentBounds: dom.contentBounds,
    layout: dom.layout,
    uiEvidence: uiEvidence(route, dom),
    modelEvidence: modelLayoutEvidence(model, dom.layout, route),
    v102Evidence: v102EvidenceForRoute(route),
    runtimeAssets,
    bridgeWorkbenchEvidence,
    bridgeBrowserSimulationEvidence,
    ...(pitWallEvidence ? { pitWallEvidence } : {}),
    scenarioEvidence: scenarioEvidence(route, model, dom.layout),
    width: artifact.width,
    height: artifact.height,
    bytes: artifact.bytes
  });
}

async function readPitWallEvidence(page) {
  return page.locator('[data-pit-wall]').evaluate((workspace) => {
    const find = name => workspace.querySelector(`[data-pit-wall-${name}]`);
    const text = element => element?.innerText.trim().replace(/\s+/g, ' ') || '';
    const board = find('board');
    const { x, y, width, height } = board.getBoundingClientRect();
    const strategy = find('tires');
    const strategyBounds = strategy.getBoundingClientRect();
    const competitor = workspace.querySelector('[data-workspace-panel="competitor-strategy"]');
    const competitorBounds = competitor.getBoundingClientRect();
    return {
      status: text(find('status')),
      layout: find('layout').querySelector('[data-layout-choice]')?.value || 'passive',
      panels: [...board.querySelectorAll('[data-workspace-panel]:not([hidden])')].map(card => {
        const rect = card.getBoundingClientRect();
        const frame = card.querySelector('iframe');
        const overlay = frame?.contentDocument?.querySelector('.overlay');
        const overlayBounds = overlay?.getBoundingClientRect();
        const frameBounds = frame?.getBoundingClientRect();
        const metricBounds = [...(overlay?.querySelectorAll('.value-segment') || [])]
          .map(cell => cell.getBoundingClientRect());
        return {
          id: card.dataset.workspacePanel, live: card.dataset.overlayVisible === 'true',
          status: text(card.querySelector('[data-panel-status]')),
          content: text(frame?.contentDocument?.querySelector('#content')).slice(0, 240),
          metricSegments: metricBounds.length,
          lastMetricRight: metricBounds.length ? Math.max(...metricBounds.map(cell => cell.right)) : null,
          overlayWidth: overlayBounds?.width ?? null,
          frameWidth: frameBounds?.width ?? null,
          bounds: { x: rect.x, y: rect.y, width: rect.width, height: rect.height }
        };
      }),
      boardVisible: !board.hidden,
      boardBounds: { x, y, width, height },
      pinControl: Boolean(find('pin')),
      timingRows: find('rows').rows.length,
      pinnedCar: text(find('rows').querySelector('[data-pinned]')),
      team: text(find('team')),
      pit: text(find('stop')),
      tireDecisionVisible: !strategy.hidden,
      tireStopRecommended: strategy.dataset.action === 'true',
      tireDecision: text(find('tire-decision')),
      tireEvidence: text(find('tire-evidence')),
      tireDecisionBounds: { x: strategyBounds.x, y: strategyBounds.y, width: strategyBounds.width, height: strategyBounds.height },
      competitor: {
        visible: !competitor.hidden && !board.hidden,
        status: text(competitor.querySelector('[data-competitor-status]')),
        fieldRows: competitor.querySelector('[data-competitor-field]').rows.length,
        timeline: text(competitor.querySelector('[data-competitor-timeline]')),
        bounds: { x: competitorBounds.x, y: competitorBounds.y, width: competitorBounds.width, height: competitorBounds.height }
      }
    };
  });
}

async function primeBridgeBrowserSimulation(page, caseId, receiverUrl) {
  const producer = await page.context().newPage();
  try {
    await producer.goto(
      `${baseUrl}/review/bridge/local/producer?case=${encodeURIComponent(caseId)}`,
      { waitUntil: 'domcontentloaded' });
    await page.goto(receiverUrl, { waitUntil: 'domcontentloaded' });
    await page.locator('#receiver-status').waitFor({ state: 'visible', timeout: 5_000 });
    await producer.getByRole('button', { name: 'Publish selected synthetic fixture' }).click();
    await page.locator('#receiver-status').filter({ hasText: 'Received one synthetic fixture event' })
      .waitFor({ state: 'visible', timeout: 5_000 });
  } finally {
    await producer.close();
  }
}

async function readBridgeWorkbenchEvidence(page, route) {
  if (route.surface !== 'browser-review-bridge-workbench') {
    return null;
  }

  return page.evaluate((fixtureVariant) => {
    const banner = document.querySelector('.boundary-banner');
    const workbench = document.querySelector('[data-workbench-surface="offline-fixture-evidence"]');
    const iframes = Array.from(document.querySelectorAll('iframe'));
    const footer = document.querySelector('.boundary-footer');
    return {
      contract: 'overlay-bridge-workbench-evidence/v1',
      developerOnly: true,
      fixtureTruth: workbench?.getAttribute('data-workbench-surface') || null,
      fixtureVariant,
      offlineBanner: String(banner?.textContent || '').replace(/\s+/g, ' ').trim(),
      noLiveRuntimeStatement: String(footer?.textContent || '').replace(/\s+/g, ' ').trim(),
      sandboxedDocumentCount: iframes.filter((frame) => frame.hasAttribute('sandbox')).length,
      scriptCount: document.querySelectorAll('script').length
    };
  }, route.fixtureVariant);
}

async function readBridgeBrowserSimulationEvidence(page, route) {
  if (route.surface !== 'browser-review-bridge-browser-simulation') {
    return null;
  }

  return page.evaluate((fixtureVariant) => {
    const shell = document.querySelector('[data-bridge-browser-simulation="receiver"]');
    const status = document.querySelector('#receiver-status');
    const decision = document.querySelector('#receiver-decision');
    const metadata = document.querySelector('#receiver-metadata');
    return {
      contract: 'overlay-bridge-browser-simulation-evidence/v1',
      developerOnly: true,
      fixtureTruth: String(metadata?.textContent || '').includes('synthetic-browser-simulation-fixture')
        ? 'synthetic-browser-simulation-fixture'
        : null,
      fixtureVariant,
      receiverRole: shell?.getAttribute('data-bridge-browser-simulation') || null,
      receiverStatus: String(status?.textContent || '').replace(/\s+/g, ' ').trim(),
      decisionText: String(decision?.textContent || '').replace(/\s+/g, ' ').trim(),
      scriptCount: document.querySelectorAll('script').length,
      usesPersistentState: false
    };
  }, route.fixtureVariant);
}

async function injectCaptureTransform(page, route) {
  const scale = Number(route.scaleTransform);
  if (!Number.isFinite(scale) || scale <= 0 || scale === 1) {
    return;
  }

  const selector = String(route.selector || '.overlay');
  await page.addStyleTag({
    content: `
      ${selector} {
        transform: scale(${scale});
        transform-origin: top left;
      }
    `
  });
}

async function injectCaptureBackdrop(page, route) {
  const backdrop = route.captureBackdrop;
  if (!backdrop?.color) {
    return null;
  }

  const selector = String(route.selector || '.overlay');
  const styleHandle = await page.addStyleTag({
    content: `
      html,
      body {
        background: ${backdrop.color} !important;
      }

      ${selector} {
        background-color: ${backdrop.color} !important;
      }
    `
  });
  return async () => {
    try {
      await styleHandle.evaluate((node) => node.remove());
    } finally {
      await styleHandle.dispose();
    }
  };
}

async function exactElementClip(element, root) {
  const box = await element.boundingBox();
  const width = Math.round(Number(root?.width ?? box?.width));
  const height = Math.round(Number(root?.height ?? box?.height));
  if (!box || width <= 0 || height <= 0) {
    return null;
  }

  return {
    x: Math.round(box.x),
    y: Math.round(box.y),
    width,
    height
  };
}

async function elementRelativeClip(element, clip) {
  const box = await element.boundingBox();
  const x = Math.round(Number(clip?.x));
  const y = Math.round(Number(clip?.y));
  const width = Math.round(Number(clip?.width));
  const height = Math.round(Number(clip?.height));
  if (!box || width <= 0 || height <= 0) {
    return null;
  }

  return {
    x: Math.round(box.x + x),
    y: Math.round(box.y + y),
    width,
    height
  };
}

async function readOverlayModel(route) {
  if (!route.overlayId || !route.surface?.endsWith('-overlay')) {
    return null;
  }

  const query = route.urlPath.includes('?') ? route.urlPath.slice(route.urlPath.indexOf('?')) : '';
  const response = await fetch(`${baseUrl}/api/overlay-model/${encodeURIComponent(route.overlayId)}${query}`, {
    headers: { accept: 'application/json' }
  });
  if (!response.ok) {
    throw new Error(`Failed to read ${route.overlayId} model for ${route.relativePath}: HTTP ${response.status}`);
  }

  const payload = await response.json();
  return payload?.model || null;
}

async function readRuntimeAssetEvidence(page, route) {
  if (!route.overlayId || !route.surface?.endsWith('-overlay')) {
    return null;
  }

  const expected = expectedRuntimeAssetEvidence(route.overlayId);
  const actualText = await page.evaluate(() => {
    const styleText = document.querySelector('style')?.textContent || '';
    const overlayScripts = Array.from(document.querySelectorAll('script'))
      .map((node) => node.textContent || '')
      .filter((text) => !text.includes("/review/events") && !text.includes("EventSource('/review/events')"));
    const scriptText = overlayScripts
      .sort((left, right) => right.length - left.length)[0] || '';
    return {
      bodyClass: document.body?.className || '',
      styleText,
      scriptText,
      styleCount: document.querySelectorAll('style').length,
      scriptCount: document.querySelectorAll('script').length
    };
  });
  const actual = {
    bodyClass: actualText.bodyClass,
    styleCount: actualText.styleCount,
    scriptCount: actualText.scriptCount,
    overlayStyleBytes: actualText.styleText.length,
    overlayStyleHash: sha256Text(actualText.styleText),
    overlayScriptBytes: actualText.scriptText.length,
    overlayScriptHash: sha256Text(actualText.scriptText)
  };

  return {
    contract: 'browser-overlay-runtime-assets/v1',
    overlayId: route.overlayId,
    expected,
    actual,
    matchesExpected:
      actual.bodyClass === expected.bodyClass
      && actual.overlayStyleHash === expected.overlayStyleHash
      && actual.overlayScriptHash === expected.overlayScriptHash
  };
}

function expectedRuntimeAssetEvidence(overlayId) {
  const html = renderOverlayHtml(overlayId);
  const styleText = extractTagText(html, 'style').join('\n');
  const scriptText = extractTagText(html, 'script')
    .filter((text) => !text.includes('/review/events'))
    .sort((left, right) => right.length - left.length)[0] || '';
  const bodyClass = /<body\s+class="([^"]*)"/i.exec(html)?.[1] || '';
  return {
    source: 'tests/browser-overlays/renderOverlayHtml',
    bodyClass,
    overlayStyleBytes: styleText.length,
    overlayStyleHash: sha256Text(styleText),
    overlayScriptBytes: scriptText.length,
    overlayScriptHash: sha256Text(scriptText)
  };
}

function extractTagText(html, tagName) {
  const blocks = [];
  const expression = new RegExp(`<${tagName}\\b[^>]*>([\\s\\S]*?)<\\/${tagName}>`, 'gi');
  let match;
  while ((match = expression.exec(html)) !== null) {
    blocks.push(match[1] || '');
  }
  return blocks;
}

function sha256Text(value) {
  return createHash('sha256').update(String(value || '')).digest('hex');
}

async function readDomDiagnostics(element) {
  return element.evaluate((node) => {
    const round = (value) => Math.round(Number(value || 0) * 1000) / 1000;
    const rectFor = (element, rootRect) => {
      const rect = element.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return null;
      return {
        x: round(rect.left - rootRect.left),
        y: round(rect.top - rootRect.top),
        width: round(rect.width),
        height: round(rect.height)
      };
    };
    const textFor = (element, limit = 160) => String(element.innerText || element.textContent || '')
      .replace(/\s+/g, ' ')
      .trim()
      .slice(0, limit) || null;
    const tableCellTextBounds = (element, bounds) => {
      const style = window.getComputedStyle(element);
      const scale = bounds.width / Number.parseFloat(style.width);
      const left = (Number.parseFloat(style.borderLeftWidth) + Number.parseFloat(style.paddingLeft)) * scale;
      const right = (Number.parseFloat(style.borderRightWidth) + Number.parseFloat(style.paddingRight)) * scale;
      return {
        x: round(bounds.x + left),
        y: bounds.y,
        width: round(bounds.width - left - right),
        height: bounds.height
      };
    };
    const textMetricsFor = (element) => {
      const text = textFor(element, 500);
      if (!text) return null;

      const rect = element.getBoundingClientRect();
      const style = window.getComputedStyle(element);
      const availableWidth = element.clientWidth || rect.width;
      const availableHeight = element.clientHeight || rect.height;
      const measuredWidth = element.scrollWidth || rect.width;
      const measuredHeight = element.scrollHeight || rect.height;
      const tolerance = 1.5;
      return {
        textLength: text.length,
        availableWidth: round(availableWidth),
        availableHeight: round(availableHeight),
        measuredWidth: round(measuredWidth),
        measuredHeight: round(measuredHeight),
        fitsWidth: measuredWidth <= availableWidth + tolerance,
        fitsHeight: measuredHeight <= availableHeight + tolerance,
        overflowX: style.overflowX || null,
        overflowY: style.overflowY || null,
        whiteSpace: style.whiteSpace || null
      };
    };
    const styleFor = (element) => {
      const style = window.getComputedStyle(element);
      return {
        color: style.color || null,
        backgroundColor: style.backgroundColor || null,
        borderColor: style.borderColor || null,
        fill: style.fill && style.fill !== 'none' ? style.fill : null,
        stroke: style.stroke && style.stroke !== 'none' ? style.stroke : null,
        opacity: style.opacity || null,
        fontFamily: style.fontFamily || null,
        fontSize: style.fontSize || null,
        fontWeight: style.fontWeight || null,
        display: style.display || null,
        cursor: style.cursor || null,
        gridTemplateColumns: style.gridTemplateColumns && style.gridTemplateColumns !== 'none'
          ? style.gridTemplateColumns
          : null,
        gridTemplateRows: style.gridTemplateRows && style.gridTemplateRows !== 'none'
          ? style.gridTemplateRows
          : null,
        borderRadius: style.borderRadius || null,
        borderTopLeftRadius: style.borderTopLeftRadius || null,
        borderTopRightRadius: style.borderTopRightRadius || null,
        borderBottomRightRadius: style.borderBottomRightRadius || null,
        borderBottomLeftRadius: style.borderBottomLeftRadius || null
      };
    };
    const controlKindFor = (tag, element) => {
      if (tag === 'button') return 'button';
      if (tag === 'a') return 'tab-link';
      if (tag === 'input') return element.getAttribute('type') || 'input';
      if (tag === 'select') return 'select';
      if (tag === 'textarea') return 'textarea';
      return null;
    };
    const numericAttribute = (element, name) => {
      const value = element.getAttribute(name);
      if (value === null || value === '') return null;
      const number = Number(value);
      return Number.isFinite(number) ? number : null;
    };
    const inheritedEvidenceKey = (element) => {
      const explicit = element.getAttribute('data-evidence-key');
      if (explicit) return explicit;

      if (element.matches('.field-label, .analysis-copy strong, .support-bridge-label')) {
        const row = element.closest('.field-row[data-evidence-key], .analysis-control-row[data-evidence-key], .status-row[data-evidence-key], .support-bridge-row[data-evidence-key]');
        const rowKey = row?.getAttribute('data-evidence-key');
        return rowKey ? `${rowKey}.label` : null;
      }

      if (element.matches('.field-value, .value-code, .support-status, .browser-url, .browser-details span, .analysis-state, .support-bridge-value')) {
        const valueContainer = element.closest('[data-evidence-role="value"][data-evidence-key]');
        const valueKey = valueContainer?.getAttribute('data-evidence-key');
        if (valueKey) return valueKey;

        const keyedContainer = element.closest('.browser-details[data-evidence-key], .field-row[data-evidence-key], .status-row[data-evidence-key], .analysis-control-row[data-evidence-key], .support-bridge-row[data-evidence-key]');
        const containerKey = keyedContainer?.getAttribute('data-evidence-key');
        return containerKey ? `${containerKey}.value` : null;
      }

      if (element.matches('.segmented, .toggle, .stepper, .slider, .text-input')) {
        const valueContainer = element.closest('[data-evidence-role="value"][data-evidence-key]');
        const valueKey = valueContainer?.getAttribute('data-evidence-key');
        if (valueKey) return valueKey;

        const keyedContainer = element.closest('.preview-control-row[data-evidence-key], .analysis-control-row[data-evidence-key], .field-row[data-evidence-key]');
        const containerKey = keyedContainer?.getAttribute('data-evidence-key');
        return containerKey ? `${containerKey}.value` : null;
      }

      return null;
    };
    const shouldCaptureRoleElement = (role, element) => {
      if (role === 'settings-field-value' && element.closest('.stepper')) {
        return false;
      }

      return true;
    };
    const attributeEvidence = (element) => {
      const tag = String(element.tagName || '').toLowerCase();
      const value = 'value' in element ? String(element.value ?? '') : null;
      const ariaPressed = element.getAttribute('aria-pressed');
      const ariaChecked = element.getAttribute('aria-checked');
      const checked = 'checked' in element
        ? Boolean(element.checked)
        : (ariaChecked === 'true' || ariaPressed === 'true'
            ? true
            : (ariaChecked === 'false' || ariaPressed === 'false' ? false : null));
      return {
        role: element.getAttribute('role') || null,
        ariaLabel: element.getAttribute('aria-label') || null,
        ariaSelected: element.getAttribute('aria-selected') || null,
        ariaPressed: ariaPressed || null,
        ariaChecked: ariaChecked || null,
        type: element.getAttribute('type') || null,
        href: element.getAttribute('href') || null,
        src: element.getAttribute('src') || null,
        alt: element.getAttribute('alt') || null,
        dataFallback: element.getAttribute('data-fallback') || null,
        evidenceKey: inheritedEvidenceKey(element),
        evidenceRole: element.getAttribute('data-evidence-role') || null,
        dataKey: element.getAttribute('data-key') || null,
        matrixKind: element.getAttribute('data-matrix-kind') || null,
        rowIndex: numericAttribute(element, 'data-row-index'),
        columnIndex: numericAttribute(element, 'data-column-index'),
        rowKey: element.getAttribute('data-row-key') || null,
        columnKey: element.getAttribute('data-column-key') || null,
        dataTone: element.getAttribute('data-tone') || null,
        panelTitle: element.matches('.panel') ? element.querySelector(':scope > h2')?.textContent?.trim() || null : null,
        value: value || null,
        checked,
        selected: 'selected' in element ? Boolean(element.selected) : null,
        disabled: 'disabled' in element ? Boolean(element.disabled) : null,
        controlKind: controlKindFor(tag, element)
      };
    };
    const roleSelectors = [
      ['settings-app', '#settings-app'],
      ['settings-shell', '.settings-window'],
      ['settings-titlebar', '.titlebar'],
      ['settings-drag-zone', '.titlebar'],
      ['settings-body', '.settings-body'],
      ['settings-sidebar', '.sidebar'],
      ['settings-sidebar-tab', '.sidebar-tab'],
      ['settings-content', '.content-card'],
      ['settings-content-header', '.content-header'],
      ['settings-content-body', '.content-body'],
      ['settings-region-tabs', '.region-segments'],
      ['settings-region-segment', '.region-segment'],
      ['settings-section', '.general-top-grid, .support-stack, .support-grid, .support-bridge-panel, .overlay-general-grid, .content-stack, .garage-preview-content, .stream-chat-content, .stream-chat-twitch, .stream-chat-streamlabs'],
      ['settings-panel', '.panel, .garage-preview-stage, .cover-preview'],
      ['settings-panel-title', '.panel h2'],
      ['settings-field-row', '.field-row, .status-row, .analysis-control-row, .support-bridge-row, .browser-details'],
      ['settings-field-label', '.field-label, .analysis-copy strong, .support-bridge-label'],
      ['settings-field-value', '.field-value, .value-code, .support-status, .analysis-state, .analysis-copy span, .support-bridge-value, .support-lan-url, .browser-url, .browser-details span'],
      ['settings-button', '.action-button, .close-button'],
      ['settings-toggle', '.toggle'],
      ['settings-check', '.check'],
      ['settings-stepper', '.stepper'],
      ['settings-slider', '.slider'],
      ['settings-textbox', '.text-input'],
      ['settings-segmented', '.segmented'],
      ['settings-segment-choice', '.segment'],
      ['settings-choice', '.choice'],
      ['settings-button-row', '.button-row'],
      ['settings-preview-summary', '.preview-summary, .preview-control-row, .body-lines p'],
      ['settings-preview-stage', '.garage-preview-stage, .cover-preview'],
      ['settings-preview-image', '.cover-image, .radar-settings-preview'],
      ['settings-matrix', '.matrix-table, .toggle-grid, .chrome-table'],
      ['settings-matrix-row', '.matrix-item, .grid-toggle-row, .chrome-row-label'],
      ['settings-matrix-cell', '.matrix-session, .matrix-visible, .matrix-head, .chrome-check, .chrome-head'],
      ['bridge-workbench', '[data-workbench-surface="offline-fixture-evidence"]'],
      ['bridge-workbench-banner', '.boundary-banner'],
      ['bridge-workbench-heading', '.workbench-heading'],
      ['bridge-workbench-case-nav', '.case-nav'],
      ['bridge-workbench-pane', '.pane-card'],
      ['bridge-workbench-fixture-document', '.pane-card iframe'],
      ['bridge-workbench-footer', '.boundary-footer'],
      ['installer-window', '.installer-window'],
      ['installer-titlebar', '.installer-titlebar'],
      ['installer-body', '.installer-body'],
      ['installer-splash', '.installer-splash'],
      ['installer-banner', '.installer-banner'],
      ['installer-content', '.installer-content'],
      ['installer-maintenance-option', '.installer-maintenance-option'],
      ['installer-cancel-body', '.installer-cancel-body'],
      ['installer-cancel-footer', '.installer-cancel-footer'],
      ['installer-information-icon', '.installer-information-icon'],
      ['installer-heading', '.installer-heading'],
      ['installer-text', '.installer-text, .installer-note, .installer-field, .installer-option'],
      ['installer-footer', '.installer-footer'],
      ['installer-button', '.installer-button'],
      ['overlay', '.overlay'],
      ['header', '.header'],
      ['title', '.title'],
      ['status', '#status'],
      ['header-items', '.header-items'],
      ['header-item', '.header-item'],
      ['time-remaining', '#time-remaining'],
      ['content', '#content'],
      ['source', '#source'],
      ['table', 'table'],
      ['thead-row', 'thead tr'],
      ['table-header-cell', 'th'],
      ['table-row', 'tbody tr'],
      ['table-cell', 'tbody td'],
      ['class-header-band', '.class-header-band'],
      ['metric-list', '.metric-list'],
      ['metric-row', '.metric'],
      ['metric-label', '.metric .label'],
      ['metric-value', '.metric .value'],
      ['metric-segment', '.value-segment'],
      ['metric-section', '.metric-section'],
      ['metric-section-title', '.metric-section-title'],
      ['tire-grid', '.tire-grid'],
      ['tire-grid-row', '.tire-grid-row'],
      ['tire-grid-cell', '.tire-grid-cell, .tire-grid-label, .tire-grid-header'],
      ['graph-panel', '.model-graph-panel'],
      ['graph-canvas', '.model-graph, canvas'],
      ['flags', '.flags-v2'],
      ['flag-cell', '.flag-cell'],
      ['flag-label', '.flag-label, .flag-cell text'],
      ['car-radar', '.radar-v2, .car-radar-v2'],
      ['radar-shape', '.radar-v2 rect, .radar-v2 circle, .radar-v2 path, .radar-v2 text, .car-radar-v2 rect, .car-radar-v2 circle, .car-radar-v2 path, .car-radar-v2 text'],
      ['track-map', '.track-map-v2, .track'],
      ['track-map-shape', '.track-map-v2 path, .track-map-v2 circle, .track-map-v2 text, .track svg path, .track svg circle, .track svg text'],
      ['garage-cover', '.garage-cover'],
      ['garage-cover-image', '.garage-cover img'],
      ['input-shell', '.input-state-v2, .input-layout'],
      ['input-graph', '.input-graph-panel, .input-graph'],
      ['input-rail', '.input-rail'],
      ['input-rail-group', '.input-bars, .input-readouts'],
      ['input-item', '.input-bar, .input-readout, .input-wheel'],
      ['input-bar', '.input-bar'],
      ['input-bar-label', '.input-bar-label'],
      ['input-bar-track', '.input-bar-track'],
      ['input-bar-fill', '.input-bar-track span'],
      ['input-bar-value', '.input-bar-value'],
      ['input-readout', '.input-readout'],
      ['input-readout-label', '.input-readout-label'],
      ['input-readout-value', '.input-readout-value'],
      ['input-wheel', '.input-wheel'],
      ['input-wheel-label', '.input-wheel-label'],
      ['input-wheel-value', '.input-wheel-value'],
      ['input-wheel-svg', '.input-wheel svg'],
      ['input-wheel-shape', '.input-wheel svg circle, .input-wheel svg line'],
      ['stream-chat-body', '.stream-chat-body, .chat'],
      ['chat-line', '.chat-line'],
      ['chat-name', '.chat-name'],
      ['chat-meta', '.chat-meta, .chat-chip'],
      ['chat-badge', '.chat-badge, .chat-badge.image'],
      ['chat-emote', '.chat-emote'],
      ['chat-text', '.chat-text']
    ];
    const text = String(node.innerText || node.textContent || '')
      .replace(/\s+/g, ' ')
      .trim()
      .slice(0, 500);
    const activeRegion = String(node.querySelector('.region-segment.active')?.textContent || '')
      .replace(/\s+/g, ' ')
      .trim();
    const matchingElements = (selector) => {
      const matches = [];
      if (node.matches?.(selector)) {
        matches.push(node);
      }
      matches.push(...Array.from(node.querySelectorAll(selector)));
      return matches;
    };
    const selectors = [
      '#settings-app',
      '.titlebar',
      '.sidebar',
      '.content-card',
      '.content-body',
      '.panel',
      '.region-segments',
      '.overlay-panel',
      '.overlay-content',
      '.content',
      '.installer-window',
      '.installer-content',
      '.installer-maintenance-option',
      '.installer-cancel-body',
      '.installer-cancel-footer',
      '.installer-footer',
      '.metric-list',
      '.table',
      '.model-graph-panel',
      '.flags-v2',
      '.car-radar-v2',
      '.track-map-v2',
      '.garage-cover',
      '.stream-chat-body',
      '[data-workbench-surface="offline-fixture-evidence"]',
      '.boundary-banner',
      '.workbench-heading',
      '.pane-card',
      '.boundary-footer',
      'canvas',
      'svg'
    ];
    const rootRect = node.getBoundingClientRect();
    const elements = [];
    for (const [role, selector] of roleSelectors) {
      matchingElements(selector).forEach((element, index) => {
        if (!shouldCaptureRoleElement(role, element)) return;
        const bounds = rectFor(element, rootRect);
        if (!bounds) return;
        elements.push({
          role,
          index,
          tag: element.tagName.toLowerCase(),
          id: element.id || null,
          className: String(element.className?.baseVal || element.className || '') || null,
          text: textFor(element),
          bounds,
          ...((role === 'table-header-cell' || role === 'table-cell')
            ? { textBounds: tableCellTextBounds(element, bounds) }
            : {}),
          styles: styleFor(element),
          textMetrics: textMetricsFor(element),
          attributes: attributeEvidence(element)
        });
      });
    }
    const rects = selectors
      .flatMap((selector) => matchingElements(selector))
      .map((element) => element.getBoundingClientRect())
      .filter((rect) => rect.width > 0 && rect.height > 0);
    if (!rects.length) {
      return {
        textSample: text || null,
        activeRegion: activeRegion || null,
        contentBounds: null,
        layout: {
          contract: 'browser-layout/v1',
          root: { x: 0, y: 0, width: round(rootRect.width), height: round(rootRect.height) },
          elements
        }
      };
    }

    const left = Math.min(...rects.map((rect) => rect.left));
    const top = Math.min(...rects.map((rect) => rect.top));
    const right = Math.max(...rects.map((rect) => rect.right));
    const bottom = Math.max(...rects.map((rect) => rect.bottom));
    const width = right - left;
    const height = bottom - top;
    return {
      textSample: text || null,
      activeRegion: activeRegion || null,
      contentBounds: {
        x: Math.round(left - rootRect.left),
        y: Math.round(top - rootRect.top),
        width: Math.round(width),
        height: Math.round(height),
        aspectRatio: height > 0 ? Number((width / height).toFixed(4)) : null
      },
      layout: {
        contract: 'browser-layout/v1',
        root: { x: 0, y: 0, width: round(rootRect.width), height: round(rootRect.height) },
        contentBounds: {
          x: round(left - rootRect.left),
          y: round(top - rootRect.top),
          width: round(width),
          height: round(height)
        },
        elements
      }
    };
  });
}

function uiEvidence(route, dom) {
  if (route.surface?.includes('installer')) {
    return installerReviewUiEvidence(route, dom);
  }

  if (!route.surface?.includes('settings')) {
    return null;
  }

  const settingsDom = settingsEvidenceDom(route, dom);
  const elements = Array.isArray(settingsDom?.layout?.elements) ? settingsDom.layout.elements : [];
  const appShell = settingsAppShellEvidence(elements, settingsDom);
  const navigation = settingsNavigationEvidence(route, elements, settingsDom);
  const sections = settingsSectionEvidence(elements);
  const layoutHealth = settingsLayoutHealthEvidence(route, settingsDom, elements, navigation);
  const coverage = settingsCoverageEvidence(elements, sections, navigation);
  return {
    contract: 'settings-ui-evidence/v1',
    surface: route.surface,
    tab: route.tab || null,
    overlayId: route.overlayId || null,
    requestedRegion: route.region || null,
    activeRegion: dom.activeRegion || null,
    previewMode: route.previewMode || null,
    unitSystem: route.unitSystem || screenshotUnitSystem,
    root: settingsDom.layout?.root || null,
    contentBounds: settingsDom.contentBounds || null,
    appShell,
    navigation,
    sections,
    layoutHealth,
    coverage,
    geometryMatrix: settingsGeometryMatrixEvidence(route, elements),
    sidebar: firstElement(elements, 'settings-sidebar'),
    content: firstElement(elements, 'settings-content'),
    contentBody: firstElement(elements, 'settings-content-body'),
    tabs: elements
      .filter((element) => element.role === 'settings-sidebar-tab')
      .map(settingElementEvidence),
    regions: elements
      .filter((element) => element.role === 'settings-region-segment')
      .map(settingElementEvidence),
    panels: elements
      .filter((element) => element.role === 'settings-panel')
      .map(settingElementEvidence),
    controls: elements
      .filter((element) => [
        'settings-field-row',
        'settings-button',
        'settings-toggle',
        'settings-check',
        'settings-stepper',
        'settings-slider',
        'settings-textbox',
        'settings-segmented',
        'settings-segment-choice',
        'settings-choice',
        'settings-button-row',
        'settings-preview-summary',
        'settings-preview-stage',
        'settings-preview-image',
        'settings-matrix',
        'settings-matrix-row',
        'settings-matrix-cell'
      ].includes(element.role))
      .map(settingElementEvidence),
    textFields: elements
      .filter((element) => [
        'settings-panel-title',
        'settings-field-label',
        'settings-field-value'
      ].includes(element.role))
      .map(settingElementEvidence),
    interaction: settingsInteractionEvidence(route, elements),
    preview: settingsPreviewEvidence(elements)
  };
}

function settingsEvidenceDom(route, dom) {
  const elements = Array.isArray(dom?.layout?.elements) ? dom.layout.elements : [];
  if (!isSettingsComponentRoute(route) || !route.clip) {
    return dom;
  }

  const capture = {
    x: Number(route.clip.x || 0),
    y: Number(route.clip.y || 0),
    width: Number(route.clip.width || 0),
    height: Number(route.clip.height || 0)
  };
  if (capture.width <= 0 || capture.height <= 0) {
    return dom;
  }

  const clippedElements = elements
    .map((element) => clipSettingsElement(element, capture))
    .filter(Boolean);
  const root = {
    x: 0,
    y: 0,
    width: capture.width,
    height: capture.height
  };
  const contentBounds = {
    ...root,
    aspectRatio: capture.height > 0 ? Number((capture.width / capture.height).toFixed(4)) : null
  };
  return {
    ...dom,
    contentBounds,
    layout: {
      ...(dom.layout || {}),
      root,
      contentBounds: root,
      elements: clippedElements
    }
  };
}

function clipSettingsElement(element, capture) {
  const bounds = element?.bounds;
  if (!bounds) return null;
  const x = Number(bounds.x || 0);
  const y = Number(bounds.y || 0);
  const width = Number(bounds.width || 0);
  const height = Number(bounds.height || 0);
  const left = Math.max(x, capture.x);
  const top = Math.max(y, capture.y);
  const right = Math.min(x + width, capture.x + capture.width);
  const bottom = Math.min(y + height, capture.y + capture.height);
  const clippedWidth = roundNumber(right - left);
  const clippedHeight = roundNumber(bottom - top);
  if (clippedWidth <= 0 || clippedHeight <= 0) return null;

  return {
    ...element,
    sourceBounds: element.sourceBounds || { ...bounds },
    bounds: {
      x: roundNumber(left - capture.x),
      y: roundNumber(top - capture.y),
      width: clippedWidth,
      height: clippedHeight
    }
  };
}

function roundNumber(value) {
  return Math.round(Number(value || 0) * 1000) / 1000;
}

function installerReviewUiEvidence(route, dom) {
  const elements = Array.isArray(dom?.layout?.elements) ? dom.layout.elements : [];
  return {
    contract: 'browser-installer-ui-evidence/v1',
    surface: route.surface,
    windowTitle: 'Tech Mates Racing Overlay Setup',
    menuId: route.menuId || null,
    root: dom.layout?.root || null,
    contentBounds: dom.contentBounds || null,
    titlebar: firstElement(elements, 'installer-titlebar'),
    content: firstElement(elements, 'installer-content') || firstElement(elements, 'installer-cancel-body'),
    footer: firstElement(elements, 'installer-footer') || firstElement(elements, 'installer-cancel-footer'),
    modal: null,
    controls: elements
      .filter((element) => [
        'installer-window',
        'installer-titlebar',
        'installer-body',
        'installer-splash',
        'installer-banner',
        'installer-content',
        'installer-maintenance-option',
        'installer-cancel-body',
        'installer-cancel-footer',
        'installer-information-icon',
        'installer-footer',
      ].includes(element.role))
      .map(settingElementEvidence),
    buttons: elements
      .filter((element) => element.role === 'installer-button')
      .map(settingElementEvidence),
    textBlocks: elements
      .filter((element) => [
        'installer-heading',
        'installer-text'
      ].includes(element.role))
      .map(settingElementEvidence),
    geometryMatrix: installerGeometryMatrixEvidence(route, elements),
    palette: [
      { color: '#ffffff', samples: 1 },
      { color: '#f4f4f4', samples: 1 },
      { color: '#0078d4', samples: 1 },
      { color: '#1f2328', samples: 1 }
    ],
    sourceAssets: [
      sourceFileEvidence('assets/brand/TMRMsiBanner.bmp'),
      sourceFileEvidence('assets/brand/TMRMsiLogo.bmp'),
      sourceFileEvidence('assets/brand/TMRLogo.png')
    ]
  };
}

function firstElement(elements, role) {
  const element = elements.find((item) => item?.role === role);
  return element ? settingElementEvidence(element) : null;
}

function settingElementEvidence(element) {
  return {
    role: element.role || null,
    id: element.id || null,
    className: element.className || null,
    text: element.text || null,
    bounds: element.bounds || null,
    sourceBounds: element.sourceBounds || null,
    styles: element.styles || null,
    textMetrics: element.textMetrics || null,
    attributes: element.attributes || null
  };
}

function settingsGeometryMatrixEvidence(route, elements) {
  const matrixElements = elements
    .filter((element) => settingsGeometryMatrixRoles.has(element.role))
    .map((element, index) => settingsGeometryElement(element, index));
  return {
    contract: 'ui-geometry-matrix/v1',
    kind: 'settings',
    surface: route.surface || null,
    tab: route.tab || null,
    overlayId: route.overlayId || null,
    requestedRegion: route.region || null,
    elementCount: matrixElements.length,
    elements: matrixElements
  };
}

function installerGeometryMatrixEvidence(route, elements) {
  const matrixElements = elements
    .filter((element) => installerGeometryMatrixRoles.has(element.role))
    .map((element, index) => installerGeometryElement(element, index));
  return {
    contract: 'ui-geometry-matrix/v1',
    kind: 'installer',
    surface: route.surface || null,
    menuId: route.menuId || null,
    elementCount: matrixElements.length,
    elements: matrixElements
  };
}

function settingsGeometryElement(element, index) {
  const attributes = element.attributes || {};
  const evidence = settingsDiagnosticElement(element, settingsGeometryElementId(element, index), index);
  return {
    ...evidence,
    sourceBounds: element.sourceBounds || null,
    evidenceKey: attributes.evidenceKey || null,
    matrixKind: attributes.matrixKind || null,
    rowIndex: attributes.rowIndex ?? null,
    columnIndex: attributes.columnIndex ?? null,
    rowKey: attributes.rowKey || null,
    columnKey: attributes.columnKey || null
  };
}

function installerGeometryElement(element, index) {
  const evidence = settingElementEvidence(element);
  return {
    role: evidence.role,
    id: installerGeometryElementId(element, index),
    text: evidence.text,
    bounds: evidence.bounds,
    sourceBounds: evidence.sourceBounds || null,
    cursor: evidence.styles?.cursor || null,
    controlKind: evidence.attributes?.controlKind || null,
    enabled: typeof evidence.attributes?.disabled === 'boolean' ? !evidence.attributes.disabled : null,
    visible: true,
    index
  };
}

function settingsGeometryElementId(element, index) {
  const attributes = element.attributes || {};
  const role = String(element.role || 'settings-element');
  if (attributes.evidenceKey) return String(attributes.evidenceKey);
  if (attributes.tabId) return `tab:${attributes.tabId}`;
  if (role === 'settings-sidebar-tab') return `tab:${settingsTabId(element)}`;
  if (attributes.regionId) return `region:${attributes.regionId}`;
  if (role === 'settings-region-segment') return `region:${settingsRegionId(element)}`;
  if (role === 'settings-panel' && attributes.panelTitle) return `panel:${slugId(attributes.panelTitle)}`;
  if (role === 'settings-panel-title') return `panel-title:${slugId(element.text)}`;
  if (attributes.matrixKind) {
    return `${attributes.matrixKind}:${role}:${attributes.rowKey || attributes.rowIndex || 'none'}:${attributes.columnKey || attributes.columnIndex || 'none'}`;
  }
  const sectionId = settingsSectionId(element, index);
  return sectionId ? `${role}:${sectionId}` : `${role}:${index}`;
}

function installerGeometryElementId(element, index) {
  const role = String(element.role || 'installer-element');
  if (element.id) return `${role}:${element.id}`;
  const textId = slugId(element.text);
  return textId ? `${role}:${textId}:${index}` : `${role}:${index}`;
}

function settingsAppShellEvidence(elements, dom) {
  return {
    contract: 'settings-app-shell-evidence/v1',
    root: dom.layout?.root || null,
    contentBounds: dom.contentBounds || null,
    shell: firstElement(elements, 'settings-shell'),
    titlebar: firstElement(elements, 'settings-titlebar'),
    dragZone: firstElement(elements, 'settings-drag-zone'),
    body: firstElement(elements, 'settings-body'),
    sidebar: firstElement(elements, 'settings-sidebar'),
    content: firstElement(elements, 'settings-content'),
    contentHeader: firstElement(elements, 'settings-content-header'),
    contentBody: firstElement(elements, 'settings-content-body')
  };
}

function settingsNavigationEvidence(route, elements, dom) {
  const tabs = elements
    .filter((element) => element.role === 'settings-sidebar-tab')
    .map((element, index) => settingsDiagnosticElement(element, settingsTabId(element), index));
  const regions = elements
    .filter((element) => element.role === 'settings-region-segment')
    .map((element, index) => settingsDiagnosticElement(element, settingsRegionId(element), index));
  const activeTabs = tabs.filter((element) => element.selected);
  const activeRegions = regions.filter((element) => element.selected);
  return {
    contract: 'settings-navigation-evidence/v1',
    requestedTab: route.tab || null,
    activeTab: activeTabs[0] || null,
    activeTabId: activeTabs[0]?.id || null,
    activeTabCount: activeTabs.length,
    tabCount: tabs.length,
    tabs,
    requestedRegion: route.region || null,
    activeRegion: dom.activeRegion || activeRegions[0]?.text || null,
    activeRegionId: activeRegions[0]?.id || null,
    activeRegionCount: activeRegions.length,
    regionCount: regions.length,
    regions
  };
}

function settingsSectionEvidence(elements) {
  const sectionRoles = new Set([
    'settings-shell',
    'settings-titlebar',
    'settings-drag-zone',
    'settings-body',
    'settings-sidebar',
    'settings-content',
    'settings-content-header',
    'settings-content-body',
    'settings-region-tabs',
    'settings-section',
    'settings-panel',
    'settings-matrix'
  ]);
  return elements
    .filter((element) => sectionRoles.has(element.role))
    .map((element, index) => ({
      sectionId: settingsSectionId(element, index),
      ...settingElementEvidence(element)
    }));
}

function settingsLayoutHealthEvidence(route, dom, elements, navigation) {
  const root = dom.layout?.root || null;
  const textOverflow = elements
    .filter(settingsTextElementOverflows)
    .map((element, index) => settingsDiagnosticElement(element, settingsSectionId(element, index), index))
    .slice(0, 24);
  const clippedElements = elements
    .filter(settingsElementIsClipped)
    .map((element, index) => settingsDiagnosticElement(element, settingsSectionId(element, index), index))
    .slice(0, 24);
  const outsideRoot = elements
    .filter((element) => root && !rectWithin(element.bounds, root, 1.5))
    .map((element, index) => settingsDiagnosticElement(element, settingsSectionId(element, index), index))
    .slice(0, 24);
  const shell = elements.find((element) => element.role === 'settings-shell');
  const content = elements.find((element) => element.role === 'settings-content');
  const contentBody = elements.find((element) => element.role === 'settings-content-body');
  const isComponentCrop = isSettingsComponentRoute(route);
  const expectsRegion = route.region
    && route.region !== 'general'
    && route.tab
    && !['general', 'support'].includes(route.tab);
  return {
    contract: 'settings-layout-health/v1',
    hasOverflowingText: textOverflow.length > 0,
    overflowingTextCount: textOverflow.length,
    overflowingTextElements: textOverflow,
    clippedElementCount: clippedElements.length,
    clippedElements,
    outsideRootCount: outsideRoot.length,
    outsideRootElements: outsideRoot,
    duplicateActiveTabs: navigation.activeTabCount > 1,
    missingActiveTab: !isComponentCrop && navigation.tabCount > 0 && navigation.activeTabCount !== 1,
    duplicateActiveRegions: navigation.activeRegionCount > 1,
    missingActiveRegion: !isComponentCrop && Boolean(expectsRegion) && navigation.regionCount > 0 && navigation.activeRegionCount !== 1,
    shellWithinRoot: root && shell?.bounds ? rectWithin(shell.bounds, root, 1.5) : null,
    contentWithinShell: shell?.bounds && content?.bounds ? rectWithin(content.bounds, shell.bounds, 1.5) : null,
    contentBodyWithinShell: shell?.bounds && contentBody?.bounds ? rectWithin(contentBody.bounds, shell.bounds, 1.5) : null
  };
}

function settingsCoverageEvidence(elements, sections, navigation) {
  const countRole = (role) => elements.filter((element) => element.role === role).length;
  return {
    contract: 'settings-coverage-evidence/v1',
    hasAppShell: countRole('settings-shell') > 0,
    hasTitlebar: countRole('settings-titlebar') > 0,
    hasSidebar: countRole('settings-sidebar') > 0,
    hasContent: countRole('settings-content') > 0,
    hasContentBody: countRole('settings-content-body') > 0,
    tabCount: navigation.tabCount,
    activeTabCount: navigation.activeTabCount,
    regionCount: navigation.regionCount,
    activeRegionCount: navigation.activeRegionCount,
    sectionCount: sections.length,
    panelCount: countRole('settings-panel'),
    controlCount: elements.filter(settingsControlElement).length,
    textFieldCount: elements.filter(settingsTextFieldElement).length
  };
}

function settingsDiagnosticElement(element, id, fallbackIndex) {
  const evidence = settingElementEvidence(element);
  return {
    role: evidence.role,
    id: id || evidence.id || null,
    text: evidence.text,
    bounds: evidence.bounds,
    sourceBounds: evidence.sourceBounds || null,
    selected: settingsElementSelected(element),
    cursor: evidence.styles?.cursor || null,
    controlKind: evidence.attributes?.controlKind || null,
    enabled: typeof evidence.attributes?.disabled === 'boolean' ? !evidence.attributes.disabled : null,
    visible: true,
    checked: evidence.attributes?.checked ?? null,
    value: evidence.attributes?.value ?? null,
    index: Number.isFinite(Number(element.index)) ? Number(element.index) : fallbackIndex
  };
}

function settingsTabId(element) {
  const attributes = element.attributes || {};
  if (attributes.tabId) return String(attributes.tabId);
  const href = String(attributes.href || '');
  if (href) {
    try {
      const parsed = new URL(href, 'http://localhost');
      return parsed.searchParams.get('tab') || 'general';
    } catch {
      // Fall through to a text-derived id; evidence should still be useful if href parsing changes.
    }
  }
  return slugId(element.text);
}

function settingsRegionId(element) {
  const attributes = element.attributes || {};
  if (attributes.regionId) return String(attributes.regionId);
  const classRegion = String(element.className || '')
    .split(/\s+/)
    .map((item) => /^region-([a-z0-9-]+)$/i.exec(item)?.[1] || null)
    .find((item) => item && item !== 'segment');
  return classRegion || slugId(element.text);
}

function settingsSectionId(element, index) {
  const attributes = element.attributes || {};
  const role = String(element.role || 'section');
  if ([
    'settings-shell',
    'settings-titlebar',
    'settings-drag-zone',
    'settings-body',
    'settings-sidebar',
    'settings-content',
    'settings-content-header',
    'settings-content-body',
    'settings-region-tabs'
  ].includes(role)) {
    return role.replace(/^settings-/, '');
  }
  if (role === 'settings-region-segment') {
    return settingsRegionId(element);
  }
  const textId = slugId(element.text);
  return attributes.evidenceKey
    || attributes.dataKey
    || (textId ? `${role.replace(/^settings-/, '')}-${textId}` : `${role}-${index}`);
}

function slugId(value) {
  const text = String(value || '')
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
  return text || null;
}

function settingsElementSelected(element) {
  const attributes = element.attributes || {};
  return attributes.selected === true
    || String(attributes.ariaSelected || '').toLowerCase() === 'true'
    || String(attributes.ariaPressed || '').toLowerCase() === 'true'
    || String(element.className || '').split(/\s+/).includes('active');
}

function settingsTextElementOverflows(element) {
  if (!settingsTextFitRole(element.role)) return false;
  const metrics = element.textMetrics || {};
  return metrics.fitsWidth === false || metrics.fitsHeight === false;
}

function settingsTextFitRole(role) {
  return [
    'settings-sidebar-tab',
    'settings-region-segment',
    'settings-panel-title',
    'settings-field-label',
    'settings-field-value',
    'settings-button',
    'settings-toggle',
    'settings-check',
    'settings-stepper',
    'settings-slider',
    'settings-textbox',
    'settings-segment-choice',
    'settings-button-row',
    'settings-preview-summary',
    'settings-choice',
    'settings-matrix-row',
    'settings-matrix-cell'
  ].includes(role);
}

function settingsElementIsClipped(element) {
  const source = element.sourceBounds;
  const bounds = element.bounds;
  if (!source || !bounds) return false;
  return numberOr(bounds.width, 0) + 0.5 < numberOr(source.width, 0)
    || numberOr(bounds.height, 0) + 0.5 < numberOr(source.height, 0);
}

function settingsControlElement(element) {
  return [
    'settings-field-row',
    'settings-button',
    'settings-toggle',
    'settings-check',
    'settings-stepper',
    'settings-slider',
    'settings-textbox',
    'settings-segmented',
    'settings-segment-choice',
    'settings-choice',
    'settings-button-row',
    'settings-preview-summary',
    'settings-preview-stage',
    'settings-preview-image',
    'settings-matrix',
    'settings-matrix-row',
    'settings-matrix-cell'
  ].includes(element.role);
}

function settingsTextFieldElement(element) {
  return [
    'settings-panel-title',
    'settings-field-label',
    'settings-field-value'
  ].includes(element.role);
}

function rectWithin(inner, outer, tolerance = 0) {
  if (!inner || !outer) return false;
  const left = numberOr(inner.x, 0);
  const top = numberOr(inner.y, 0);
  const right = left + numberOr(inner.width, 0);
  const bottom = top + numberOr(inner.height, 0);
  const outerLeft = numberOr(outer.x, 0);
  const outerTop = numberOr(outer.y, 0);
  const outerRight = outerLeft + numberOr(outer.width, 0);
  const outerBottom = outerTop + numberOr(outer.height, 0);
  return left >= outerLeft - tolerance
    && top >= outerTop - tolerance
    && right <= outerRight + tolerance
    && bottom <= outerBottom + tolerance;
}

function settingsInteractionEvidence(route, elements) {
  const settingsElements = elements
    .filter((element) => String(element.role || '').startsWith('settings-'))
    .map(settingElementEvidence);
  const cursorCounts = new Map();
  for (const element of settingsElements) {
    const cursor = String(element.styles?.cursor || '').trim() || 'unknown';
    cursorCounts.set(cursor, (cursorCounts.get(cursor) || 0) + 1);
  }
  const moveCursorElements = settingsElements
    .filter((element) => ['move', 'grab', 'grabbing', 'all-scroll'].includes(String(element.styles?.cursor || '').trim()))
    .map((element) => ({
      role: element.role,
      text: element.text,
      bounds: element.bounds,
      cursor: element.styles?.cursor || null
    }));
  const interactiveCursorElements = settingsElements
    .filter((element) => {
      const cursor = String(element.styles?.cursor || '').trim();
      const kind = String(element.attributes?.controlKind || '').trim();
      return cursor === 'pointer' || ['button', 'checkbox', 'radio', 'range', 'tab-link'].includes(kind);
    })
    .slice(0, 24)
    .map((element) => ({
      role: element.role,
      text: element.text,
      bounds: element.bounds,
      cursor: element.styles?.cursor || null,
      controlKind: element.attributes?.controlKind || null
    }));
  const passiveChrome = settingsElements
    .filter((element) => [
      'settings-app',
      'settings-titlebar',
      'settings-drag-zone',
      'settings-shell',
      'settings-content',
      'settings-content-header',
      'settings-content-body'
    ].includes(element.role))
    .map((element) => ({
      role: element.role,
      text: element.text,
      bounds: element.bounds,
      cursor: element.styles?.cursor || null
    }));

  return {
    contract: 'settings-interaction-evidence/v1',
    v102: ['V102-001', 'V102-002'],
    tab: route.tab || null,
    requestedRegion: route.region || null,
    settingsSurfaceDraggable: true,
    dragHandlePolicy: 'settings-titlebar-drags-window',
    cursorCounts: Object.fromEntries([...cursorCounts].sort((left, right) => left[0].localeCompare(right[0]))),
    passiveChrome,
    interactiveCursorElements,
    moveCursorElements
  };
}

function settingsPreviewEvidence(elements) {
  const previewRoles = new Set([
    'overlay',
    'header',
    'content',
    'source',
    'settings-preview-stage',
    'settings-preview-image',
    'table',
    'metric-list',
    'graph-panel',
    'flags',
    'car-radar',
    'track-map',
    'input-shell',
    'stream-chat-body'
  ]);
  const previewElements = elements
    .filter((element) => previewRoles.has(element.role))
    .map(settingElementEvidence);
  if (!previewElements.length) {
    return null;
  }

  return {
    elementCount: previewElements.length,
    elements: previewElements
  };
}

function modelLayoutEvidence(model, layout, route = null) {
  if (!model || typeof model !== 'object') {
    return null;
  }

  const scaleContext = modelEvidenceScaleContext(model, route);
  const tableRendering = tableRenderedEvidence(layout);
  const metricRendering = metricRenderedEvidence(layout);
  let gridRowCursor = 0;
  return {
    contract: 'overlay-model-layout-evidence/v1',
    bodyKind: stringOrNull(model.bodyKind),
    unitSystem: screenshotUnitSystem,
    scale: scaleContext,
    columns: (Array.isArray(model.columns) ? model.columns : []).map((column, index) => {
      const rendered = tableRendering.headers[index] || null;
      return {
        index,
        label: stringOrNull(column?.label),
        dataKey: stringOrNull(column?.dataKey),
        configuredWidth: Number.isFinite(Number(column?.width)) ? Number(column.width) : null,
        renderedWidth: numberOrNull(rendered?.bounds?.width),
        alignment: stringOrNull(column?.alignment),
        bounds: rendered?.bounds || null,
        textBounds: rendered?.textBounds || null,
        foreground: rendered?.styles?.color || null,
        background: rendered?.styles?.backgroundColor || null
      };
    }),
    rows: (Array.isArray(model.rows) ? model.rows : []).slice(0, 80).map((row, index) =>
      tableRowEvidence(row, index, tableRendering)),
    metrics: (Array.isArray(model.metrics) ? model.metrics : []).map((row, index) =>
      metricEvidence(row, renderedMetricRowFor(metricRendering, row, index), metricRendering)),
    metricSections: (Array.isArray(model.metricSections) ? model.metricSections : []).map((section) => ({
      title: stringOrNull(section?.title),
      bounds: renderedMetricSectionBounds(metricRendering, section?.title),
      outerBounds: renderedMetricSectionOuterBounds(metricRendering, section?.title),
      rows: (Array.isArray(section?.rows) ? section.rows : []).map((row) =>
        metricEvidence(row, renderedMetricRowFor(metricRendering, row), metricRendering))
    })),
    gridSections: (Array.isArray(model.gridSections) ? model.gridSections : []).map((section, sectionIndex) => {
      const grid = renderedGridForSection(metricRendering, section, sectionIndex);
      const renderedHeaders = renderedGridHeaders(metricRendering, grid);
      return {
        title: stringOrNull(section?.title),
        bounds: grid?.bounds || null,
        headers: Array.isArray(section?.headers) ? section.headers.map((header) => String(header ?? '')) : [],
        renderedHeaders: renderedHeaders.map((cell, index) => renderedCellEvidence(cell, index, cell?.text || null)),
        rows: (Array.isArray(section?.rows) ? section.rows : []).map((row, index) => {
          const renderedRow = metricRendering.tireRows[gridRowCursor++] || null;
          const renderedCells = renderedGridCellsForRow(metricRendering, renderedRow?.bounds);
          return {
            index,
            label: stringOrNull(row?.label),
            tone: stringOrNull(row?.tone),
            bounds: renderedRow?.bounds || null,
            cells: (Array.isArray(row?.cells) ? row.cells : []).map((cell, cellIndex) => ({
              value: stringOrNull(cell?.value),
              tone: stringOrNull(cell?.tone),
              bounds: renderedGridCellBounds(renderedCells, cellIndex, cell?.value)
            }))
          };
        })
      };
    }),
    graph: graphModelEvidence(model, layout, scaleContext),
    inputs: model.inputs ? inputEvidence(model.inputs, layout, scaleContext) : null,
    flags: model.flags ? {
      count: arrayLength(model.flags?.flags),
      kinds: (Array.isArray(model.flags?.flags) ? model.flags.flags : []).map((flag) => stringOrNull(flag?.kind)),
      visualKinds: (Array.isArray(model.flags?.flags) ? model.flags.flags : []).map((flag) => flagVisualKind(flag)),
      gridColumns: flagGrid(arrayLength(model.flags?.flags)).columns,
      gridRows: flagGrid(arrayLength(model.flags?.flags)).rows,
      grid: {
        columns: flagGrid(arrayLength(model.flags?.flags)).columns,
        rows: flagGrid(arrayLength(model.flags?.flags)).rows
      },
      cells: flagCellEvidence(model.flags, layout, scaleContext)
    } : null,
    carRadar: carRadarVectorEvidence(model.carRadar?.renderModel, layout),
    trackMap: trackMapVectorEvidence(model.trackMap?.renderModel || model.trackMap, layout),
    garageCover: model.garageCover ? garageCoverEvidence(model.garageCover, layout) : null,
    streamChat: model.streamChat ? streamChatEvidence(model.streamChat, layout) : null
  };
}

function modelEvidenceScaleContext(model, route = null) {
  const routeScaleTransform = positiveScaleOrNull(route?.scaleTransform);
  const routeMinScale = positiveScaleOrNull(route?.minScale);
  const modelRenderScale = positiveScaleOrNull(graphEvidenceRenderScale(model)) || null;
  const effectiveRenderScale = routeScaleTransform
    || (modelRenderScale && modelRenderScale !== 1 ? modelRenderScale : null)
    || routeMinScale
    || modelRenderScale
    || 1;
  return {
    routeScaleTransform,
    routeMinScale,
    modelRenderScale,
    effectiveRenderScale: roundNumber(effectiveRenderScale)
  };
}

function tableRenderedEvidence(layout) {
  const elements = Array.isArray(layout?.elements) ? layout.elements : [];
  const headers = elements.filter((element) => element.role === 'table-header-cell');
  const rows = elements.filter((element) => element.role === 'table-row');
  const cells = elements.filter((element) => element.role === 'table-cell');
  const renderedRows = rows.map((row, index) => {
    const rowBounds = row.bounds;
    const rowCells = cells
      .filter((cell) => overlapsVertically(cell.bounds, rowBounds))
      .sort((a, b) => numberOr(a.bounds?.x, 0) - numberOr(b.bounds?.x, 0));
    return {
      index,
      row,
      cells: rowCells
    };
  });
  return { headers, rows: renderedRows };
}

function tableRowEvidence(row, index, tableRendering) {
  const rendered = tableRendering.rows[index] || null;
  return {
    index,
    kind: row?.rowKind || (row?.isClassHeader ? 'class-header' : 'row'),
    isClassHeader: Boolean(row?.isClassHeader),
    isPlaceholder: Boolean(row?.isPlaceholder),
    isReference: Boolean(row?.isReference || row?.isFocus || row?.isReferenceCar),
    isPartial: Boolean(row?.isPartial),
    classColorHex: stringOrNull(row?.carClassColorHex),
    headerTitle: stringOrNull(row?.headerTitle),
    headerDetail: stringOrNull(row?.headerDetail),
    relativeLapDelta: numberOrNull(row?.relativeLapDelta),
    penalty: row?.penalty ?? null,
    text: rendered?.row?.text || null,
    foreground: rendered?.row?.styles?.color || null,
    background: rendered?.row?.styles?.backgroundColor || null,
    classList: classListForElement(rendered?.row),
    bounds: rendered?.row?.bounds || null,
    cells: Array.isArray(row?.cells) ? row.cells.map((cell) => String(cell ?? '')) : [],
    renderedCells: (rendered?.cells || []).map((cell, cellIndex) =>
      renderedCellEvidence(cell, cellIndex, tableRendering.headers[cellIndex]?.text || null))
  };
}

function renderedCellEvidence(cell, index, column) {
  return {
    columnIndex: index,
    column: stringOrNull(column),
    text: cell?.text || null,
    value: cell?.text || null,
    foreground: cell?.styles?.color || null,
    background: cell?.styles?.backgroundColor || null,
    bounds: cell?.bounds || null,
    textBounds: cell?.textBounds || null,
    textMetrics: cell?.textMetrics || null
  };
}

function renderedGridForSection(metricRendering, section, sectionIndex) {
  const grids = Array.isArray(metricRendering?.grids) ? metricRendering.grids : [];
  if (grids.length === 1) return grids[0];
  const title = String(section?.title || '').trim().toUpperCase();
  if (title) {
    const matching = grids.find((grid) => String(grid?.text || '').toUpperCase().includes(title));
    if (matching) return matching;
  }

  return grids[sectionIndex] || null;
}

function renderedGridHeaders(metricRendering, grid) {
  const headers = (Array.isArray(metricRendering?.tireCells) ? metricRendering.tireCells : [])
    .filter((cell) => String(cell.className || '').includes('tire-grid-header'));
  if (!grid?.bounds) {
    return headers;
  }

  return headers.filter((cell) => rectWithin(cell.bounds, grid.bounds, 1));
}

function classListForElement(element) {
  return String(element?.className || '')
    .split(/\s+/)
    .map((item) => item.trim())
    .filter(Boolean);
}

function garageCoverEvidence(garageCover, layout) {
  const cover = findElementBounds(layout, 'garage-cover', 'garage-cover') || null;
  const image = findElementBounds(layout, 'garage-cover-image') || null;
  return {
    shouldCover: booleanOrNull(garageCover?.shouldCover),
    settings: garageCover?.browserSettings || null,
    detection: garageCover?.detection || null,
    detectionState: stringOrNull(garageCover?.detection?.state),
    detectionIsFresh: booleanOrNull(garageCover?.detection?.isFresh),
    detectionText: stringOrNull(garageCover?.detection?.displayText),
    bounds: cover,
    imageBounds: image
  };
}

function streamChatEvidence(streamChat, layout) {
  const streamGeometry = geometry.streamChat || {};
  const maxRows = Math.max(1, Math.round(numberOr(streamGeometry.maxRows, 36)));
  const renderedRows = elementsForRole(layout, 'chat-line').sort(compareBounds);
  const renderedNames = elementsForRole(layout, 'chat-name').sort(compareBounds);
  const renderedTexts = elementsForRole(layout, 'chat-text').sort(compareBounds);
  const renderedEmotes = elementsForRole(layout, 'chat-emote').sort(compareBounds);
  const rows = Array.isArray(streamChat?.rows) ? streamChat.rows : [];
  return {
    settings: streamChat?.settings || null,
    rowCount: rows.length,
    renderedRowCount: renderedRows.length,
    firstRenderedText: renderedRows[0]?.text || null,
    lastRenderedText: renderedRows[renderedRows.length - 1]?.text || null,
    badgeCount: rows.reduce((count, row) => count + (Array.isArray(row?.badges) ? row.badges.length : 0), 0),
    metadataCount: rows.reduce((count, row) => count + (Array.isArray(row?.metadata) ? row.metadata.length : 0), 0),
    emoteCount: renderedEmotes.length,
    rows: rows.slice(-maxRows).map((row, index) => ({
      index,
      name: stringOrNull(row?.name),
      text: stringOrNull(row?.text),
      kind: stringOrNull(row?.kind),
      authorColorHex: stringOrNull(row?.authorColorHex),
      metadata: Array.isArray(row?.metadata) ? row.metadata.map((item) => String(item ?? '')) : [],
      badges: Array.isArray(row?.badges) ? row.badges.map((badge) => ({
        id: stringOrNull(badge?.id),
        version: stringOrNull(badge?.version),
        label: stringOrNull(badge?.label),
        roomId: stringOrNull(badge?.roomId)
      })) : [],
      segments: Array.isArray(row?.segments) ? row.segments.map((segment) => ({
        kind: stringOrNull(segment?.kind),
        text: stringOrNull(segment?.text),
        imageUrl: stringOrNull(segment?.imageUrl)
      })) : [],
      bounds: renderedRows[index]?.bounds || null,
      nameBounds: renderedNames[index]?.bounds || null,
      textBounds: renderedTexts[index]?.bounds || null
    }))
  };
}

function metricRenderedEvidence(layout) {
  const elements = Array.isArray(layout?.elements) ? layout.elements : [];
  return {
    metricRows: elements.filter((element) => element.role === 'metric-row'),
    metricLabels: elements.filter((element) => element.role === 'metric-label'),
    metricValues: elements.filter((element) => element.role === 'metric-value'),
    metricSegments: elements.filter((element) => element.role === 'metric-segment'),
    sections: elements.filter((element) => element.role === 'metric-section-title'),
    grids: elements.filter((element) => element.role === 'tire-grid'),
    tireRows: elements.filter((element) => element.role === 'tire-grid-row'),
    tireCells: elements.filter((element) => element.role === 'tire-grid-cell')
  };
}

function renderedMetricRowFor(metricRendering, row, fallbackIndex = null) {
  const label = stringOrNull(row?.label);
  if (label) {
    const normalized = normalizeEvidenceText(label);
    const labelElement = metricRendering.metricLabels.find((candidate) =>
      normalizeEvidenceText(candidate.text) === normalized);
    if (labelElement) {
      const byLabelBounds = metricRendering.metricRows.find((candidate) =>
        overlapsVertically(candidate.bounds, labelElement.bounds));
      if (byLabelBounds) {
        return byLabelBounds;
      }
    }

    const byText = metricRendering.metricRows.find((candidate) =>
      normalizeEvidenceText(candidate.text).startsWith(normalized));
    if (byText) {
      return byText;
    }
  }

  return fallbackIndex === null ? null : metricRendering.metricRows[fallbackIndex] || null;
}

function renderedMetricSectionBounds(metricRendering, title) {
  return metricSectionTitleContentBounds(renderedMetricSectionOuterBounds(metricRendering, title));
}

function renderedMetricSectionOuterBounds(metricRendering, title) {
  const normalized = normalizeEvidenceText(title);
  if (!normalized) {
    return null;
  }

  return metricRendering.sections.find((candidate) =>
    normalizeEvidenceText(candidate.text) === normalized)?.bounds || null;
}

function metricSectionTitleContentBounds(bounds) {
  if (!bounds) {
    return null;
  }

  const inset = numberOr(geometry.metricRows?.sectionTitleInsetX, 0);
  if (inset <= 0) {
    return bounds;
  }

  const width = Math.max(1, numberOr(bounds.width, 0) - inset * 2);
  return {
    ...bounds,
    x: roundNumber(numberOr(bounds.x, 0) + inset),
    width: roundNumber(width)
  };
}

function metricEvidence(row, rendered = null, metricRendering = null) {
  const segmentElements = rendered
    ? metricRenderedEvidenceForBounds(rendered.bounds, metricRendering)
    : [];
  return {
    label: stringOrNull(row?.label),
    value: stringOrNull(row?.value),
    tone: stringOrNull(row?.tone),
    rowColorHex: stringOrNull(row?.rowColorHex || row?.carClassColorHex),
    foreground: rendered?.styles?.color || null,
    background: rendered?.styles?.backgroundColor || null,
    bounds: rendered?.bounds || null,
    segments: (Array.isArray(row?.segments) ? row.segments : []).map((segment, index) => ({
      index,
      label: stringOrNull(segment?.label),
      value: stringOrNull(segment?.value),
      tone: stringOrNull(segment?.tone),
      accentHex: stringOrNull(segment?.accentHex),
      rotationDegrees: numberOrNull(segment?.rotationDegrees),
      bounds: segmentElements[index]?.bounds || null,
      foreground: segmentElements[index]?.styles?.color || null,
      background: segmentElements[index]?.styles?.backgroundColor || null
    }))
  };
}

function metricRenderedEvidenceForBounds(bounds, metricRendering) {
  if (!bounds || !metricRendering) {
    return [];
  }
  return metricRendering.metricSegments
    .filter((segment) => overlapsVertically(segment.bounds, bounds))
    .sort((left, right) => numberOr(left.bounds?.x, 0) - numberOr(right.bounds?.x, 0));
}

function renderedGridCellsForRow(metricRendering, rowBounds) {
  if (!rowBounds) {
    return [];
  }

  return metricRendering.tireCells
    .filter((cell) =>
      !String(cell.className || '').includes('tire-grid-label')
      && !String(cell.className || '').includes('tire-grid-header')
      && overlapsVertically(cell.bounds, rowBounds))
    .sort((left, right) => numberOr(left.bounds?.x, 0) - numberOr(right.bounds?.x, 0));
}

function renderedGridCellBounds(renderedCells, cellIndex, value) {
  const direct = renderedCells[cellIndex] || null;
  if (direct?.bounds) {
    return direct.bounds;
  }

  const text = stringOrNull(value);
  if (!text) {
    return null;
  }

  return renderedCells.find((cell) => cell.text === text)?.bounds || null;
}

function flagCellEvidence(flags, layout, scaleContext = null) {
  const renderedFlags = Array.isArray(flags?.flags) ? flags.flags : [];
  const grid = flagGrid(renderedFlags.length);
  const svgBounds = findElementBounds(layout, 'flags', 'flags-v2') || findElementBounds(layout, 'content');
  const renderScale = effectiveRenderScale(scaleContext);
  const unscaledSvgBounds = svgBounds ? inverseScaleRect(svgBounds, renderScale) : null;
  const unscaledCells = unscaledSvgBounds
    ? computedFlagCells(unscaledSvgBounds, grid, renderedFlags.length)
    : null;
  const cells = unscaledCells
    ? unscaledCells.map((cell) => scaleRectEvidence(cell, renderScale))
    : elementsForRole(layout, 'flag-cell').map((element) => element.bounds);
  return renderedFlags.map((flag, index) => {
    const unscaledCellBounds = unscaledCells?.[index] || null;
    const cellBounds = cells[index] || null;
    const clothBounds = unscaledCellBounds
      ? scaleRectEvidence(flagClothBounds(unscaledCellBounds), renderScale)
      : cellBounds ? flagClothBounds(cellBounds) : null;
    const labelBounds = unscaledCellBounds
      ? scaleRectEvidence(flagLabelBounds(unscaledCellBounds), renderScale)
      : cellBounds ? flagLabelBounds(cellBounds) : null;
    return {
      index,
      row: Math.floor(index / Math.max(1, grid.columns)),
      column: index % Math.max(1, grid.columns),
      kind: stringOrNull(flag?.kind),
      visualKind: flagVisualKind(flag),
      label: stringOrNull(flag?.label),
      detail: stringOrNull(flag?.detail),
      fill: flagColor(flagVisualKind(flag)),
      bounds: cellBounds,
      clothBounds,
      labelBounds
    };
  });
}

function flagGrid(count) {
  if (count <= 1) return { columns: 1, rows: 1, compact: false };
  if (count <= flagGeometryNumber('gridTwoCountMaximum', 2)) return { columns: 2, rows: 1, compact: false };
  if (count <= flagGeometryNumber('gridFourCountMaximum', 4)) return { columns: 2, rows: 2, compact: true };
  if (count <= flagGeometryNumber('gridSixCountMaximum', 6)) return { columns: 3, rows: 2, compact: true };
  const columns = flagGeometryNumber('gridMaximumColumns', 4);
  return { columns, rows: Math.ceil(count / columns), compact: true };
}

function computedFlagCells(svgBounds, grid, count) {
  const padding = flagGeometryNumber('outerPadding', 8);
  const gap = flagGeometryNumber('cellGap', 8);
  const bounds = {
    x: svgBounds.x + padding,
    y: svgBounds.y + padding,
    width: Math.max(1, svgBounds.width - padding * 2),
    height: Math.max(1, svgBounds.height - padding * 2)
  };
  const cellWidth = (bounds.width - (grid.columns - 1) * gap) / Math.max(1, grid.columns);
  const cellHeight = (bounds.height - (grid.rows - 1) * gap) / Math.max(1, grid.rows);
  return Array.from({ length: count }, (_unused, index) => {
    const row = Math.floor(index / Math.max(1, grid.columns));
    const column = index % Math.max(1, grid.columns);
    return rectEvidence({
      x: bounds.x + column * (cellWidth + gap),
      y: bounds.y + row * (cellHeight + gap),
      width: cellWidth,
      height: cellHeight
    });
  });
}

function flagClothBounds(cell) {
  const compact = cell.height < flagGeometryNumber('compactCellHeightThreshold', 92)
    || cell.width < flagGeometryNumber('compactCellWidthThreshold', 132);
  const labelHeight = compact ? flagGeometryNumber('compactLabelHeight', 16) : flagGeometryNumber('labelHeight', 18);
  const flagAreaHeight = Math.max(flagGeometryNumber('flagAreaMinimumHeight', 32), cell.height - labelHeight);
  const poleX = cell.x + Math.max(flagGeometryNumber('poleMinimumInsetX', 12), cell.width * flagGeometryNumber('poleInsetFractionX', 0.16));
  const clothLeft = poleX + flagGeometryNumber('clothLeftOffset', 1);
  const clothWidth = Math.max(flagGeometryNumber('clothMinimumWidth', 48), cell.x + cell.width - clothLeft - flagGeometryNumber('clothRightInset', 8));
  const clothHeight = Math.max(
    flagGeometryNumber('clothMinimumHeight', 24),
    Math.min(flagAreaHeight * flagGeometryNumber('clothAreaHeightFraction', 0.7), clothWidth * flagGeometryNumber('clothWidthHeightFraction', 0.58)));
  const clothTop = cell.y + Math.max(flagGeometryNumber('clothTopMinimum', 4), (flagAreaHeight - clothHeight) * flagGeometryNumber('clothTopFraction', 0.32));
  return rectEvidence({
    x: clothLeft,
    y: clothTop,
    width: clothWidth,
    height: clothHeight
  });
}

function flagLabelBounds(cell) {
  const insetX = flagGeometryNumber('labelInsetX', 2);
  return rectEvidence({
    x: cell.x + insetX,
    y: cell.y,
    width: Math.max(1, cell.width - insetX * 2),
    height: Math.max(1, cell.height - flagGeometryNumber('labelBottomInset', 1))
  });
}

function flagGeometryNumber(key, fallback) {
  return geometryNumber(flagsGeometry?.[key], fallback);
}

function flagVisualKind(flag) {
  const kind = String(flag?.kind || '').trim().toLowerCase();
  const label = String(flag?.label || '').trim().toLowerCase();
  if (kind === 'debris' || label === 'debris') return 'debris';
  return kind || null;
}

function flagColor(kind) {
  const token = String(kind || '').toLowerCase();
  if (token === 'green') return 'rgb(48, 214, 109)';
  if (token === 'blue') return 'rgb(55, 162, 255)';
  if (token === 'debris') return 'orange-yellow-striped';
  if (token === 'yellow' || token === 'caution') return 'rgb(255, 207, 74)';
  if (token === 'red') return 'rgb(236, 76, 86)';
  if (token === 'white') return 'rgb(246, 248, 250)';
  if (token === 'checkered') return 'checkered';
  if (token === 'black' || token === 'meatball') return 'rgb(8, 10, 12)';
  return null;
}

function carRadarVectorEvidence(renderModel, layout) {
  if (!renderModel) {
    return null;
  }

  const sourceWidth = numberOr(renderModel.width, 300);
  const sourceHeight = numberOr(renderModel.height, 300);
  const target = findElementBounds(layout, 'car-radar', 'car-radar-v2')
    || findElementBounds(layout, 'car-radar', 'radar-v2')
    || findElementBounds(layout, 'content');
  const scale = vectorScale(target, sourceWidth, sourceHeight);
  const strokeScale = vectorStrokeScale(scale);
  const shouldRender = renderModel.shouldRender === true;
  const primitives = shouldRender ? [
    vectorShapePrimitive('background', 'ellipse', renderModel.background, scale),
    ...(Array.isArray(renderModel.rings) ? renderModel.rings.map((ring, index) =>
      vectorShapePrimitive(`ring-${index + 1}`, 'ring', ring, scale)) : []),
    renderModel.multiclassArc
      ? vectorShapePrimitive('multiclass-arc', 'arc', renderModel.multiclassArc, scale)
      : null
  ].filter(Boolean) : [];
  const items = shouldRender ? (Array.isArray(renderModel.cars) ? renderModel.cars : []).map((car, index) => ({
    kind: stringOrNull(car?.kind) || 'car',
    id: stringOrNull(car?.id) || index,
    carIdx: numberOrNull(car?.carIdx),
    bounds: scaleRect(scale, car),
    fill: colorToCss(car?.fill),
    stroke: colorToCss(car?.stroke),
    strokeWidth: scaleScalarEvidence(car?.strokeWidth, strokeScale),
    label: stringOrNull(car?.label)
  })) : [];
  const labels = shouldRender ? (Array.isArray(renderModel.labels) ? renderModel.labels : []).map((label) => ({
    text: stringOrNull(label?.text),
    bounds: scaleRect(scale, label),
    fontSize: scaleScalarEvidence(label?.fontSize, strokeScale),
    bold: Boolean(label?.bold),
    alignment: stringOrNull(label?.alignment),
    color: colorToCss(label?.color)
  })) : [];

  return {
    shouldRender,
    width: numberOrNull(renderModel.width),
    height: numberOrNull(renderModel.height),
    targetBounds: target || null,
    scaleX: scale?.scaleX || null,
    scaleY: scale?.scaleY || null,
    strokeScale,
    carCount: arrayLength(renderModel.cars),
    itemCount: items.length,
    primitiveCount: primitives.length,
    labelCount: labels.length,
    ringCount: shouldRender ? arrayLength(renderModel.rings) : 0,
    surfaceAlpha: shouldRender ? 1 : 0,
    items,
    primitives,
    labels
  };
}

function trackMapVectorEvidence(renderModel, layout) {
  if (!renderModel) {
    return null;
  }

  const sourceWidth = numberOr(renderModel.width, 360);
  const sourceHeight = numberOr(renderModel.height, 360);
  const target = findElementBounds(layout, 'track-map', 'track-map-v2')
    || findElementBounds(layout, 'track-map', 'track')
    || findElementBounds(layout, 'content');
  const scale = vectorScale(target, sourceWidth, sourceHeight);
  const strokeScale = vectorStrokeScale(scale);
  const primitives = [...(renderModel.primitives || []), ...(renderModel.pitRejoin?.primitives || [])]
    .map((primitive, index) => vectorPrimitiveEvidence(primitive, index, scale));
  const items = (Array.isArray(renderModel.markers) ? renderModel.markers : [])
    .map((marker, index) => trackMapMarkerEvidence(marker, index, scale));
  const labels = (Array.isArray(renderModel.markers) ? renderModel.markers : [])
    .filter((marker) => stringOrNull(marker?.label))
    .map((marker) => trackMapMarkerLabelEvidence(marker, scale))
    .concat((renderModel.labels || []).map((label) => ({
      text: stringOrNull(label.text),
      bounds: scaleRect(scale, label.bounds),
      fontSize: scaleScalarEvidence(label.fontSize, strokeScale),
      bold: Boolean(label.bold),
      alignment: stringOrNull(label.alignment),
      color: colorToCss(label.color)
    })));

  return {
    markerCount: arrayLength(renderModel.markers),
    itemCount: items.length,
    primitiveCount: primitives.length,
    labelCount: labels.length,
    width: numberOrNull(renderModel.width),
    height: numberOrNull(renderModel.height),
    mapKind: stringOrNull(renderModel.mapKind),
    pitRejoin: renderModel.pitRejoin?.evidence || null,
    isAvailable: booleanOrNull(renderModel.isAvailable),
    targetBounds: target || null,
    scaleX: scale?.scaleX || null,
    scaleY: scale?.scaleY || null,
    strokeScale,
    shouldRender: renderModel.isAvailable === false ? false : true,
    items,
    primitives,
    labels
  };
}

function vectorShapePrimitive(id, kind, shape, scale) {
  if (!shape) {
    return null;
  }

  const strokeScale = vectorStrokeScale(scale);
  return {
    kind,
    id,
    bounds: scaleRect(scale, shape),
    points: [],
    closed: false,
    startDegrees: numberOrNull(shape?.startDegrees),
    sweepDegrees: numberOrNull(shape?.sweepDegrees),
    fill: colorToCss(shape?.fill),
    stroke: colorToCss(shape?.stroke),
    strokeWidth: scaleScalarEvidence(shape?.strokeWidth, strokeScale)
  };
}

function vectorPrimitiveEvidence(primitive, index, scale) {
  const strokeScale = vectorStrokeScale(scale);
  const points = (Array.isArray(primitive?.points) ? primitive.points : [])
    .map((point) => scalePoint(scale, point))
    .filter(Boolean);
  const rect = primitive?.rect || primitive?.bounds || null;
  return {
    kind: stringOrNull(primitive?.kind) || 'path',
    id: index,
    bounds: rect ? scaleRect(scale, rect) : boundsForPoints(points),
    points,
    closed: Boolean(primitive?.closed),
    startDegrees: numberOrNull(primitive?.startDegrees),
    sweepDegrees: numberOrNull(primitive?.sweepDegrees),
    fill: colorToCss(primitive?.fill),
    stroke: colorToCss(primitive?.stroke),
    strokeWidth: scaleScalarEvidence(primitive?.strokeWidth, strokeScale)
  };
}

function trackMapMarkerEvidence(marker, index, scale) {
  const strokeScale = vectorStrokeScale(scale);
  const markerRadius = numberOr(marker?.radius, 0);
  const alertRingRadius = numberOr(marker?.alertRingRadius, 0);
  const radius = Math.max(markerRadius, alertRingRadius);
  const center = scalePoint(scale, { x: marker?.x, y: marker?.y });
  const scaledRadiusX = radius * numberOr(scale?.scaleX, 1);
  const scaledRadiusY = radius * numberOr(scale?.scaleY, 1);
  return {
    kind: marker?.isFocus ? 'focus-marker' : 'car-marker',
    id: Number.isFinite(Number(marker?.carIdx)) ? Number(marker.carIdx) : index,
    bounds: center ? rectEvidence({
      x: center.x - scaledRadiusX,
      y: center.y - scaledRadiusY,
      width: scaledRadiusX * 2,
      height: scaledRadiusY * 2
    }) : null,
    fill: colorToCss(marker?.fill),
    stroke: colorToCss(marker?.stroke),
    strokeWidth: scaleScalarEvidence(marker?.strokeWidth, strokeScale),
    label: stringOrNull(marker?.label),
    labelColor: colorToCss(marker?.labelColor),
    alertKind: stringOrNull(marker?.alertKind),
    penalty: marker?.penaltyBadge?.penalty ?? null,
    penaltyBadgeBounds: marker?.penaltyBadge ? scaleRect(scale, marker.penaltyBadge.bounds) : null,
    alertRingBounds: center && alertRingRadius > 0
      ? rectEvidence({
        x: center.x - alertRingRadius * numberOr(scale?.scaleX, 1),
        y: center.y - alertRingRadius * numberOr(scale?.scaleY, 1),
        width: alertRingRadius * 2 * numberOr(scale?.scaleX, 1),
        height: alertRingRadius * 2 * numberOr(scale?.scaleY, 1)
      })
      : null,
    alertRingStroke: colorToCss(marker?.alertRingStroke),
    alertRingStrokeWidth: scaleScalarEvidence(marker?.alertRingStrokeWidth, strokeScale)
  };
}

function trackMapMarkerLabelEvidence(marker, scale) {
  const strokeScale = vectorStrokeScale(scale);
  const center = scalePoint(scale, { x: marker?.x, y: marker?.y });
  const fontSize = numberOr(marker?.labelFontSize, 7.6) * numberOr(scale?.scaleY, 1);
  const radius = numberOr(marker?.radius, 5.7) * numberOr(scale?.scaleX, 1);
  return {
    text: stringOrNull(marker?.label),
    bounds: center ? rectEvidence({
      x: center.x - radius,
      y: center.y - fontSize,
      width: radius * 2,
      height: fontSize * 1.4
    }) : null,
    fontSize: scaleScalarEvidence(marker?.labelFontSize, strokeScale),
    bold: true,
    alignment: 'center',
    color: colorToCss(marker?.labelColor)
  };
}

function vectorScale(target, sourceWidth, sourceHeight) {
  if (!target || !Number.isFinite(sourceWidth) || sourceWidth <= 0 || !Number.isFinite(sourceHeight) || sourceHeight <= 0) {
    return null;
  }

  return {
    target,
    scaleX: target.width / sourceWidth,
    scaleY: target.height / sourceHeight
  };
}

function scaleRect(scale, rect) {
  if (!rect) {
    return null;
  }

  if (!scale) {
    return rectEvidence(rect);
  }

  return rectEvidence({
    x: scale.target.x + numberOr(rect.x, 0) * scale.scaleX,
    y: scale.target.y + numberOr(rect.y, 0) * scale.scaleY,
    width: numberOr(rect.width, 0) * scale.scaleX,
    height: numberOr(rect.height, 0) * scale.scaleY
  });
}

function scalePoint(scale, point) {
  if (!point || !Number.isFinite(Number(point.x)) || !Number.isFinite(Number(point.y))) {
    return null;
  }

  if (!scale) {
    return {
      x: round(point.x),
      y: round(point.y)
    };
  }

  return {
    x: round(scale.target.x + Number(point.x) * scale.scaleX),
    y: round(scale.target.y + Number(point.y) * scale.scaleY)
  };
}

function boundsForPoints(points) {
  const valid = (Array.isArray(points) ? points : [])
    .filter((point) => Number.isFinite(point?.x) && Number.isFinite(point?.y));
  if (!valid.length) {
    return null;
  }

  const left = Math.min(...valid.map((point) => point.x));
  const top = Math.min(...valid.map((point) => point.y));
  const right = Math.max(...valid.map((point) => point.x));
  const bottom = Math.max(...valid.map((point) => point.y));
  return rectEvidence({
    x: left,
    y: top,
    width: Math.max(0.001, right - left),
    height: Math.max(0.001, bottom - top)
  });
}

function rectEvidence(rect) {
  if (!rect) {
    return null;
  }

  return {
    x: round(rect.x),
    y: round(rect.y),
    width: round(rect.width),
    height: round(rect.height)
  };
}

function elementsForRole(layout, role) {
  const elements = Array.isArray(layout?.elements) ? layout.elements : [];
  return elements.filter((element) => element.role === role);
}

function rectIntersects(first, second) {
  if (!first || !second) {
    return false;
  }

  const firstLeft = numberOr(first.x, 0);
  const firstTop = numberOr(first.y, 0);
  const firstRight = firstLeft + numberOr(first.width, 0);
  const firstBottom = firstTop + numberOr(first.height, 0);
  const secondLeft = numberOr(second.x, 0);
  const secondTop = numberOr(second.y, 0);
  const secondRight = secondLeft + numberOr(second.width, 0);
  const secondBottom = secondTop + numberOr(second.height, 0);
  return firstRight > secondLeft
    && firstLeft < secondRight
    && firstBottom > secondTop
    && firstTop < secondBottom;
}

function compareBounds(left, right) {
  const topDelta = numberOr(left?.bounds?.y, 0) - numberOr(right?.bounds?.y, 0);
  if (Math.abs(topDelta) > 0.5) return topDelta;
  return numberOr(left?.bounds?.x, 0) - numberOr(right?.bounds?.x, 0);
}

function overlapsVertically(first, second) {
  if (!first || !second) {
    return false;
  }

  const top = Math.max(numberOr(first.y, 0), numberOr(second.y, 0));
  const bottom = Math.min(
    numberOr(first.y, 0) + numberOr(first.height, 0),
    numberOr(second.y, 0) + numberOr(second.height, 0));
  return bottom - top >= Math.min(numberOr(first.height, 0), numberOr(second.height, 0)) * 0.35;
}

function colorToCss(color) {
  if (!color) {
    return null;
  }

  if (typeof color === 'string') {
    return color || null;
  }

  const red = Math.max(0, Math.min(255, Math.round(numberOr(color.red, 0))));
  const green = Math.max(0, Math.min(255, Math.round(numberOr(color.green, 0))));
  const blue = Math.max(0, Math.min(255, Math.round(numberOr(color.blue, 0))));
  const alpha = Math.max(0, Math.min(1, numberOr(color.alpha, 255) / 255));
  return `rgba(${red}, ${green}, ${blue}, ${Number(alpha.toFixed(3))})`;
}

function normalizeEvidenceText(value) {
  return String(value || '')
    .replace(/\s+/g, ' ')
    .trim()
    .toLowerCase();
}

function scenarioEvidence(route, model, layout = null) {
  const sourceFiles = [
    route.sourceContract,
    route.moduleAsset
  ].filter(Boolean).map(sourceFileEvidence);
  const modelSummary = model ? {
    title: stringOrNull(model.title),
    status: stringOrNull(model.status),
    source: stringOrNull(model.source),
    bodyKind: stringOrNull(model.bodyKind),
    shouldRender: booleanOrNull(model.shouldRender),
    rowCount: modelRowCount(model, layout),
    metricCount: arrayLength(model.metrics) + arrayLength(model.metricSections) + arrayLength(model.gridSections),
    flagCount: arrayLength(model.flags?.flags),
    carRadarCarCount: arrayLength(model.carRadar?.renderModel?.cars),
    trackMapMarkerCount: arrayLength(model.trackMap?.renderModel?.markers || model.trackMap?.markers)
  } : null;
  const base = {
    contract: 'screenshot-scenario-evidence/v1',
    surface: route.surface,
    renderer: route.renderer,
    sourceContract: route.sourceContract || null,
    moduleAsset: route.moduleAsset || null,
    overlayId: route.overlayId || null,
    tab: route.tab || null,
    region: route.region || null,
    previewMode: route.previewMode || null,
    unitSystem: route.unitSystem || screenshotUnitSystem,
    routeAlias: route.routeAlias || null,
    fixtureVariant: route.fixtureVariant || null,
    captureMode: route.captureMode || null,
    cropBounds: route.clip || null,
    configuredOverlaySize: route.configuredOverlaySize || null,
    minScale: route.minScale || null,
    scaleTransform: route.scaleTransform || null,
    comparisonMode: route.comparisonMode || null,
    comparisonLimit: route.comparisonLimit || null,
    compositingMode: route.compositingMode || null,
    captureBackdrop: route.captureBackdrop || null,
    fixture: route.surface === 'browser-review-bridge-workbench'
      ? 'browser-review-offline-bridge-workbench-fixture'
      : route.surface?.includes('settings')
      ? 'browser-review-settings-fixture'
      : route.surface?.includes('installer')
        ? 'browser-review-installer-fixture'
        : 'browser-review-preview-fixture',
    urlPath: route.urlPath,
    selector: route.selector,
    settingsContract: {
      unitSystem: route.unitSystem || screenshotUnitSystem,
      unitToggleLifecycle: 'browser-review-renders-model-values-without-native-form-lifecycle'
    },
    provenance: model?.effectiveSettings?.rendered?.provenance || null,
    v102Evidence: v102EvidenceForRoute(route),
    sourceFiles,
    modelSummary,
    modelHash: model ? stableHash(model) : null
  };

  return {
    ...base,
    sourceHash: stableHash(sourceFiles),
    scenarioHash: stableHash(base)
  };
}

function v102EvidenceForRoute(route) {
  const ids = new Set();
  if (route.surface?.includes('settings')) {
    for (const id of v102EvidenceBySettingsTab.get(route.tab || 'general') || []) {
      ids.add(id);
    }
  }
  for (const id of v102EvidenceByOverlay.get(route.overlayId) || []) {
    ids.add(id);
  }
  for (const id of v102EvidenceByFixture.get(route.fixtureVariant) || []) {
    ids.add(id);
  }
  if (route.routeAlias) {
    ids.add('V102-015');
    ids.add('V102-027');
  }
  return [...ids].sort();
}

function sourceFileEvidence(relativePath) {
  const absolutePath = resolve(repoRoot, relativePath);
  if (!existsSync(absolutePath)) {
    return {
      path: relativePath,
      exists: false,
      bytes: null,
      sha256: null
    };
  }

  const data = readFileSync(absolutePath);
  return {
    path: relativePath,
    exists: true,
    bytes: data.length,
    sha256: createHash('sha256').update(data).digest('hex')
  };
}

function stableHash(value) {
  return createHash('sha256').update(stableJson(value)).digest('hex');
}

function stableJson(value) {
  if (value === null || typeof value !== 'object') {
    return JSON.stringify(value);
  }

  if (Array.isArray(value)) {
    return `[${value.map(stableJson).join(',')}]`;
  }

  return `{${Object.keys(value)
    .sort()
    .map((key) => `${JSON.stringify(key)}:${stableJson(value[key])}`)
    .join(',')}}`;
}

function graphModelEvidence(model, layout, scaleContext = null) {
  if (model?.graph) {
    return graphEvidence(model.graph, layout, model, scaleContext);
  }

  if (model?.bodyKind === 'graph' && Array.isArray(model?.points)) {
    return graphEvidence({
      points: model.points,
      startSeconds: 0,
      endSeconds: Math.max(1, model.points.length - 1),
      maxGapSeconds: Math.max(1, ...model.points.map(Number).filter(Number.isFinite)),
      comparisonLabel: stringOrNull(model?.status) || '--'
    }, layout, model, scaleContext);
  }

  return null;
}

function graphEvidence(graph, layout, model = null, scaleContext = null) {
  const canvasBounds = findElementBounds(layout, 'graph-canvas', 'model-graph');
  const renderScale = scaleContext ? effectiveRenderScale(scaleContext) : graphEvidenceRenderScale(model);
  const geometryBounds = canvasBounds && renderScale !== 1
    ? inverseScaleRect(canvasBounds, renderScale)
    : canvasBounds;
  const geometry = geometryBounds
    ? scaleGraphGeometry(browserGraphGeometry(graph, geometryBounds), renderScale)
    : null;
  const geometrySeries = Array.isArray(geometry?.series) ? geometry.series : [];
  return {
    startSeconds: numberOrNull(graph?.startSeconds),
    endSeconds: numberOrNull(graph?.endSeconds),
    maxGapSeconds: numberOrNull(graph?.maxGapSeconds),
    lapReferenceSeconds: numberOrNull(graph?.lapReferenceSeconds),
    selectedSeriesCount: numberOrNull(graph?.selectedSeriesCount),
    metricDeadbandSeconds: numberOrNull(graph?.metricDeadbandSeconds),
    comparisonLabel: stringOrNull(graph?.comparisonLabel),
    showGraph: graph?.showGraph !== false,
    showTrendMetrics: graph?.showTrendMetrics !== false,
    canvasBounds,
    gridLines: geometry?.gridLines || null,
    geometry,
    series: (Array.isArray(graph?.series) ? graph.series : []).map((series, index) => ({
      index,
      carIdx: numberOrNull(series?.carIdx),
      classPosition: numberOrNull(series?.classPosition),
      isReference: Boolean(series?.isReference),
      isClassLeader: Boolean(series?.isClassLeader),
      alpha: numberOrNull(series?.alpha),
      isStickyExit: Boolean(series?.isStickyExit),
      isStale: Boolean(series?.isStale),
      pointCount: arrayLength(series?.points),
      baseColor: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.baseColor || stringOrNull(series?.baseColor),
      renderedColor: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.renderedColor || stringOrNull(series?.renderedColor),
      effectiveAlpha: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.effectiveAlpha ?? null,
      strokeWidth: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.strokeWidth ?? null,
      isDashed: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.isDashed ?? null,
      endpointLabel: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.endpointLabel || null,
      latestPoint: geometrySeries.find((candidate) => candidate.sourceIndex === index)?.latestPoint || null
    })),
    threatCarIdx: numberOrNull(graph?.threatCarIdx),
    activeThreat: graph?.activeThreat ? graphThreatEvidence(graph.activeThreat) : null,
    trendMetricCount: arrayLength(graph?.trendMetrics),
    trendMetrics: (Array.isArray(graph?.trendMetrics) ? graph.trendMetrics : []).map((metric, index) => ({
      index,
      label: stringOrNull(metric?.label),
      focusGapChangeSeconds: numberOrNull(metric?.focusGapChangeSeconds),
      state: stringOrNull(metric?.state),
      stateLabel: stringOrNull(metric?.stateLabel),
      completedReferenceLaps: numberOrNull(metric?.completedReferenceLaps),
      primaryPitSeconds: numberOrNull(metric?.primaryPit?.seconds),
      primaryPitLap: numberOrNull(metric?.primaryPit?.lap),
      primaryPitActive: booleanOrNull(metric?.primaryPit?.isActive),
      comparisonPitSeconds: numberOrNull(metric?.comparisonPit?.seconds),
      comparisonPitLap: numberOrNull(metric?.comparisonPit?.lap),
      threatPitSeconds: numberOrNull(metric?.threatPit?.seconds),
      threatPitLap: numberOrNull(metric?.threatPit?.lap),
      valueText: graphMetricValueText(metric),
      chaserText: graphMetricChaserText(metric),
      primaryText: stringOrNull(metric?.primaryText),
      threatText: stringOrNull(metric?.threatText),
      comparisonText: stringOrNull(metric?.comparisonText)
    })),
    weatherCount: arrayLength(graph?.weather),
    pitWindowCount: arrayLength(graph?.pitWindows),
    leaderChangeCount: arrayLength(graph?.leaderChanges),
    driverChangeCount: arrayLength(graph?.driverChanges)
  };
}

function graphEvidenceRenderScale(model) {
  const browserSource = model?.effectiveSettings?.rendered?.browserSource || {};
  const explicitScale = Number(browserSource.scale);
  if (Number.isFinite(explicitScale) && explicitScale > 0) {
    return roundNumber(explicitScale);
  }

  const width = Number(browserSource.width);
  const baseWidth = Number(browserSource.baseWidth);
  if (Number.isFinite(width) && Number.isFinite(baseWidth) && width > 0 && baseWidth > 0) {
    return roundNumber(width / baseWidth);
  }

  return 1;
}

function positiveScaleOrNull(value) {
  const scale = Number(value);
  return Number.isFinite(scale) && scale > 0 ? roundNumber(scale) : null;
}

function effectiveRenderScale(scaleContext = null) {
  return positiveScaleOrNull(scaleContext?.effectiveRenderScale) || 1;
}

function vectorStrokeScale(scale) {
  if (!scale) {
    return 1;
  }

  const scaleX = Number(scale.scaleX);
  const scaleY = Number(scale.scaleY);
  if (!Number.isFinite(scaleX) || scaleX <= 0 || !Number.isFinite(scaleY) || scaleY <= 0) {
    return 1;
  }

  return roundNumber(Math.min(scaleX, scaleY));
}

function scaleScalarEvidence(value, scale) {
  if (value === null || value === undefined || value === '') {
    return null;
  }

  const number = Number(value);
  if (!Number.isFinite(number)) {
    return null;
  }

  return roundNumber(number * (positiveScaleOrNull(scale) || 1));
}

function inverseScaleRect(rect, scale) {
  if (!rect || !Number.isFinite(scale) || scale <= 0 || scale === 1) {
    return rect;
  }

  return {
    x: roundNumber(numberOr(rect.x, 0) / scale),
    y: roundNumber(numberOr(rect.y, 0) / scale),
    width: roundNumber(numberOr(rect.width, 0) / scale),
    height: roundNumber(numberOr(rect.height, 0) / scale)
  };
}

function scaleGraphGeometry(geometry, scale) {
  if (!geometry || !Number.isFinite(scale) || scale <= 0 || scale === 1) {
    return geometry;
  }

  return {
    ...geometry,
    frame: scaleRectEvidence(geometry.frame, scale),
    plot: scaleRectEvidence(geometry.plot, scale),
    axis: scaleRectEvidence(geometry.axis, scale),
    labelLane: scaleRectEvidence(geometry.labelLane, scale),
    metricsTable: scaleRectEvidence(geometry.metricsTable, scale),
    gridLines: (geometry.gridLines || []).map((line) => scaleLineEvidence(line, scale)),
    weatherBands: (geometry.weatherBands || []).map((band) => ({
      ...band,
      bounds: scaleRectEvidence(band.bounds, scale)
    })),
    pitWindows: (geometry.pitWindows || []).map((band) => ({
      ...band,
      bounds: scaleRectEvidence(band.bounds, scale)
    })),
    markers: (geometry.markers || []).map((marker) => ({
      ...marker,
      start: scalePointEvidence(marker.start, scale),
      end: scalePointEvidence(marker.end, scale)
    })),
    metricRows: (geometry.metricRows || []).map((row) => ({
      ...row,
      bounds: scaleRectEvidence(row.bounds, scale),
      cells: (row.cells || []).map((cell) => ({
        ...cell,
        bounds: scaleRectEvidence(cell.bounds, scale),
        textMetrics: scaleCanvasTextMetrics(cell.textMetrics, scale)
      }))
    })),
    series: (geometry.series || []).map((series) => ({
      ...series,
      strokeWidth: numberOrNull(Number(series.strokeWidth) * scale),
      latestPoint: scalePointEvidence(series.latestPoint, scale),
      points: (series.points || []).map((point) => ({
        ...point,
        point: scalePointEvidence(point.point, scale)
      }))
    }))
  };
}

function scaleLineEvidence(line, scale) {
  return {
    ...line,
    strokeWidth: numberOrNull(Number(line?.strokeWidth) * scale),
    start: scalePointEvidence(line?.start, scale),
    end: scalePointEvidence(line?.end, scale)
  };
}

function scaleRectEvidence(rect, scale) {
  if (!rect) return rect;
  return {
    ...rect,
    x: roundNumber(numberOr(rect.x, 0) * scale),
    y: roundNumber(numberOr(rect.y, 0) * scale),
    width: roundNumber(numberOr(rect.width, 0) * scale),
    height: roundNumber(numberOr(rect.height, 0) * scale)
  };
}

function scalePointEvidence(point, scale) {
  if (!point) return point;
  return {
    ...point,
    x: roundNumber(numberOr(point.x, 0) * scale),
    y: roundNumber(numberOr(point.y, 0) * scale)
  };
}

function scaleCanvasTextMetrics(metrics, scale) {
  if (!metrics) return metrics;
  return {
    ...metrics,
    availableWidth: roundNumber(numberOr(metrics.availableWidth, 0) * scale),
    availableHeight: roundNumber(numberOr(metrics.availableHeight, 0) * scale),
    measuredWidth: roundNumber(numberOr(metrics.measuredWidth, 0) * scale),
    measuredHeight: roundNumber(numberOr(metrics.measuredHeight, 0) * scale)
  };
}

function browserGraphGeometry(graph, canvasBounds) {
  const local = browserGapGraphLayout(canvasBounds.width, canvasBounds.height, graph);
  const scale = graph?.scale || { isFocusRelative: false, maxGapSeconds: graph?.maxGapSeconds };
  const maxGapSeconds = Math.max(1, numberOr(scale?.maxGapSeconds, graph?.maxGapSeconds, 1));
  const rawSeries = Array.isArray(graph?.series) ? graph.series : [];
  if (graph?.showGraph === false) {
    return {
      frame: canvasBounds,
      plot: null,
      axis: null,
      labelLane: null,
      metricsTable: local.metricsRect ? offsetRect(canvasBounds, local.metricsRect) : null,
      scale: scale?.isFocusRelative === true ? 'focus-relative' : 'leader',
      aheadSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.aheadSeconds) : null,
      behindSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.behindSeconds) : null,
      latestReferenceGapSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.latestReferenceGapSeconds) : null,
      gridLines: [],
      weatherBands: [],
      pitWindows: [],
      markers: [],
      metricRows: graphMetricRows(local.metricsRect, graph, canvasBounds),
      series: []
    };
  }

  if (rawSeries.length === 0 && Array.isArray(graph?.points) && graph.points.length > 0) {
    return browserFallbackGraphGeometry(graph, canvasBounds, local);
  }

  const orderedSeries = rawSeries
    .map((series, sourceIndex) => ({ series, sourceIndex }))
    .sort((a, b) =>
      Number(Boolean(a.series?.isClassLeader)) - Number(Boolean(b.series?.isClassLeader))
      || Number(Boolean(a.series?.isReference)) - Number(Boolean(b.series?.isReference)));
  return {
    frame: canvasBounds,
    plot: offsetRect(canvasBounds, local.plot),
    axis: offsetRect(canvasBounds, local.axis),
    labelLane: offsetRect(canvasBounds, local.labelLane),
    metricsTable: local.metricsRect ? offsetRect(canvasBounds, local.metricsRect) : null,
    scale: scale?.isFocusRelative === true ? 'focus-relative' : 'leader',
    aheadSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.aheadSeconds) : null,
    behindSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.behindSeconds) : null,
    latestReferenceGapSeconds: scale?.isFocusRelative === true ? numberOrNull(scale?.latestReferenceGapSeconds) : null,
    gridLines: graphGridLines(graph, scale, local.plot, maxGapSeconds, canvasBounds),
    weatherBands: graphWeatherBands(graph, local.plot, canvasBounds),
    pitWindows: graphPitWindows(graph, local.plot, canvasBounds),
    markers: graphMarkers(graph, scale, local.plot, maxGapSeconds, canvasBounds),
    metricRows: graphMetricRows(local.metricsRect, graph, canvasBounds),
    series: orderedSeries.map(({ series, sourceIndex }, drawIndex) =>
      graphSeriesGeometry(graph, scale, local.plot, maxGapSeconds, canvasBounds, series, sourceIndex, drawIndex))
  };
}

function browserFallbackGraphGeometry(graph, canvasBounds, local) {
  const values = graph.points.map(Number).filter(Number.isFinite);
  const max = Math.max(1, ...values.map((value) => Math.max(0, value)));
  const points = values.map((value, index) => {
    const progress = index / Math.max(1, values.length - 1);
    const normalized = Math.max(0, value) / max;
    return {
      axisSeconds: index,
      gapSeconds: value,
      startsSegment: index === 0,
      point: offsetPoint(canvasBounds, {
        x: local.plot.x + progress * local.plot.width,
        y: local.plot.y + normalized * local.plot.height
      })
    };
  });
  return {
    frame: canvasBounds,
    plot: offsetRect(canvasBounds, local.plot),
    axis: offsetRect(canvasBounds, local.axis),
    labelLane: offsetRect(canvasBounds, local.labelLane),
    metricsTable: local.metricsRect ? offsetRect(canvasBounds, local.metricsRect) : null,
    scale: 'leader',
    aheadSeconds: null,
    behindSeconds: null,
    latestReferenceGapSeconds: null,
    gridLines: graphGridLines(graph, { isFocusRelative: false, maxGapSeconds: max }, local.plot, max, canvasBounds),
    weatherBands: [],
    pitWindows: [],
    markers: [],
    metricRows: [],
    series: [{
      sourceIndex: 0,
      drawIndex: 0,
      carIdx: null,
      classPosition: null,
      isReference: true,
      isClassLeader: false,
      pointCount: values.length,
      baseColor: '#00e8ff',
      renderedColor: colorWithAlpha('#00e8ff', 1),
      alpha: 1,
      effectiveAlpha: 1,
      strokeWidth: 2,
      isDashed: false,
      endpointLabel: 'trend',
      latestPoint: points[points.length - 1]?.point || null,
      points
    }]
  };
}

function graphSeriesGeometry(graph, scale, plot, maxGapSeconds, canvasBounds, series, sourceIndex, drawIndex) {
  const baseColor = graphSeriesColor(series, sourceIndex, graph?.threatCarIdx);
  const alpha = clamp01(numberOr(series?.alpha, 1));
  const effectiveAlpha = alpha * graphSeriesAlphaMultiplier(series, graph?.threatCarIdx);
  const points = (Array.isArray(series?.points) ? series.points : [])
    .filter((point) => Number.isFinite(point?.axisSeconds) && Number.isFinite(point?.gapSeconds))
    .sort((a, b) => a.axisSeconds - b.axisSeconds)
    .map((point) => ({
      axisSeconds: numberOrNull(point.axisSeconds),
      gapSeconds: numberOrNull(point.gapSeconds),
      startsSegment: Boolean(point.startsSegment),
      point: offsetPoint(canvasBounds, graphPoint(graph, scale, plot, maxGapSeconds, point.axisSeconds, point.gapSeconds))
    }));
  const latest = points[points.length - 1] || null;
  return {
    sourceIndex,
    drawIndex,
    carIdx: numberOrNull(series?.carIdx),
    classPosition: numberOrNull(series?.classPosition),
    isReference: Boolean(series?.isReference),
    isClassLeader: Boolean(series?.isClassLeader),
    pointCount: arrayLength(series?.points),
    baseColor,
    renderedColor: colorWithAlpha(baseColor, effectiveAlpha),
    alpha,
    effectiveAlpha,
    strokeWidth: series?.isReference ? 2.6 : series?.isClassLeader ? 1.8 : 1.25,
    isDashed: Boolean(series?.isStale || series?.isStickyExit),
    endpointLabel: series?.isClassLeader
      ? 'P1'
      : Number.isFinite(series?.classPosition)
        ? `P${series.classPosition}`
        : `#${series?.carIdx ?? '--'}`,
    latestPoint: latest?.point || null,
    points
  };
}

function graphWeatherBands(graph, plot, canvasBounds) {
  const weather = Array.isArray(graph?.weather) ? graph.weather : [];
  const domain = graphDomain(graph);
  return weather
    .map((point, index) => {
      const color = weatherColor(point?.condition);
      if (!color) return null;
      const nextAxis = Number.isFinite(weather[index + 1]?.axisSeconds) ? weather[index + 1].axisSeconds : domain.end;
      const start = Math.max(domain.start, numberOr(point?.axisSeconds, domain.start));
      const end = Math.min(domain.end, nextAxis);
      if (end <= start) return null;
      const x = axisToX(graph, plot, start);
      const nextX = axisToX(graph, plot, end);
      return {
        kind: String(point?.condition ?? ''),
        startAxisSeconds: round(start),
        endAxisSeconds: round(end),
        bounds: offsetRect(canvasBounds, { x, y: plot.y, width: Math.max(1, nextX - x), height: plot.height }),
        color
      };
    })
    .filter(Boolean);
}

function graphPitWindows(graph, plot, canvasBounds) {
  const windows = Array.isArray(graph?.pitWindows) ? graph.pitWindows : [];
  const domain = graphDomain(graph);
  return windows
    .map((window) => {
      const start = Math.max(domain.start, numberOr(window?.entryAxisSeconds, domain.start));
      const end = Math.min(domain.end, Number.isFinite(window?.exitAxisSeconds) ? window.exitAxisSeconds : domain.end);
      if (end <= start) return null;
      const x = axisToX(graph, plot, start);
      const nextX = axisToX(graph, plot, end);
      if (nextX <= x) return null;
      return {
        kind: 'pit-window',
        startAxisSeconds: round(start),
        endAxisSeconds: round(end),
        carIdx: numberOrNull(window?.carIdx),
        classPosition: numberOrNull(window?.classPosition),
        isReference: Boolean(window?.isReference),
        isActive: Boolean(window?.isActive),
        durationSeconds: numberOrNull(window?.durationSeconds),
        lap: numberOrNull(window?.lap),
        bounds: offsetRect(canvasBounds, { x, y: plot.y, width: Math.max(1, nextX - x), height: plot.height }),
        color: window?.isActive === true ? 'rgba(112, 224, 146, 0.19)' : 'rgba(112, 224, 146, 0.13)'
      };
    })
    .filter(Boolean);
}

function graphMarkers(graph, scale, plot, maxGapSeconds, canvasBounds) {
  const markers = [];
  for (const marker of Array.isArray(graph?.leaderChanges) ? graph.leaderChanges : []) {
    if (!Number.isFinite(marker?.axisSeconds)) continue;
    const x = axisToX(graph, plot, marker.axisSeconds);
    markers.push({
      kind: 'leader-change',
      label: 'leader',
      axisSeconds: numberOrNull(marker.axisSeconds),
      start: offsetPoint(canvasBounds, { x, y: plot.y }),
      end: offsetPoint(canvasBounds, { x, y: plot.y + plot.height }),
      color: 'rgba(255, 255, 255, 0.45)'
    });
  }

  for (const marker of Array.isArray(graph?.driverChanges) ? graph.driverChanges : []) {
    if (!Number.isFinite(marker?.axisSeconds) || !Number.isFinite(marker?.gapSeconds)) continue;
    if (isGapReferenceSwitchMarker(marker)) continue;
    const point = graphPoint(graph, scale, plot, maxGapSeconds, marker.axisSeconds, marker.gapSeconds);
    markers.push({
      kind: 'driver-change',
      label: stringOrNull(marker?.label),
      axisSeconds: numberOrNull(marker.axisSeconds),
      gapSeconds: numberOrNull(marker.gapSeconds),
      carIdx: numberOrNull(marker?.carIdx),
      isReference: Boolean(marker?.isReference),
      start: offsetPoint(canvasBounds, point),
      end: offsetPoint(canvasBounds, point),
      color: marker?.isReference ? '#70e092' : '#cdd8e4'
    });
  }

  return markers;
}

function isGapReferenceSwitchMarker(marker) {
  const label = String(marker?.label || '').trim();
  return Boolean(marker?.isReference) && label.toUpperCase() === 'REF';
}

function graphMetricRows(metricsRect, graph, canvasBounds) {
  const metrics = Array.isArray(graph?.trendMetrics) ? graph.trendMetrics.filter(Boolean) : [];
  if (!metricsRect || metrics.length === 0) return [];
  const layout = graphMetricTableLayout(metricsRect, metrics.length);
  return metrics.map((metric, index) => {
    const y = layout.rowsTop + index * layout.rowHeight;
    const rowHeight = Math.max(10, Math.min(14, layout.rowHeight));
    const textTop = y - rowHeight / 2;
    const row = { x: metricsRect.x + 8, y: textTop, width: metricsRect.width - 16, height: rowHeight };
    const columns = graphMetricColumnBounds(metricsRect, textTop, rowHeight);
    return {
      index,
      text: stringOrNull(metric?.label),
      state: stringOrNull(metric?.state),
      bounds: offsetRect(canvasBounds, row),
      cells: [
        graphMetricCell('Metric', stringOrNull(metric?.label), columns.label, canvasBounds),
        graphMetricCell(stringOrNull(graph?.comparisonLabel) || '--', graphMetricValueText(metric), columns.value, canvasBounds),
        graphMetricCell('Threat', graphMetricChaserText(metric), columns.threat, canvasBounds)
      ]
    };
  });
}

function graphMetricTableLayout(metricsRect, metricCount) {
  const rowsTop = metricsRect.y + gapGeometryNumber('metricsRowsTopOffset', 48);
  const availableHeight = Math.max(
    1,
    metricsRect.y + metricsRect.height - gapGeometryNumber('metricsBottomPadding', 8) - rowsTop);
  return {
    contentLeft: metricsRect.x + gapGeometryNumber('metricsTableInset', 10),
    contentRight: metricsRect.x + metricsRect.width - gapGeometryNumber('metricsTableInset', 10),
    rowsTop,
    rowHeight: Math.max(
      gapGeometryNumber('metricsRowMinHeight', 12),
      Math.min(gapGeometryNumber('metricsRowMaxHeight', 26), availableHeight / Math.max(1, metricCount)))
  };
}

function graphMetricColumnBounds(metricsRect, y, height) {
  const inset = gapGeometryNumber('metricsTableInset', 10);
  const gap = gapGeometryNumber('metricsColumnGap', 6);
  const contentLeft = metricsRect.x + inset;
  const contentWidth = Math.max(1, metricsRect.width - inset * 2);
  const labelWidth = Math.max(48, Math.min(56, contentWidth * 0.25));
  const valueWidth = Math.max(64, Math.min(76, contentWidth * 0.32));
  const threatWidth = Math.max(1, contentWidth - labelWidth - valueWidth - gap * 2);
  const valueLeft = contentLeft + labelWidth + gap;
  const threatLeft = valueLeft + valueWidth + gap;
  return {
    label: { x: contentLeft, y, width: labelWidth, height },
    value: { x: valueLeft, y, width: valueWidth, height },
    threat: { x: threatLeft, y, width: threatWidth, height }
  };
}

function gapGeometryNumber(key, fallback) {
  return numberOr(gapGraphGeometry?.[key], fallback);
}

function graphMetricCell(column, text, bounds, canvasBounds) {
  return {
    column,
    text,
    bounds: offsetRect(canvasBounds, bounds),
    textMetrics: estimatedCanvasTextMetrics(text, bounds.width, bounds.height, {
      fontSize: 8,
      averageGlyphWidth: 4.9
    })
  };
}

function estimatedCanvasTextMetrics(text, availableWidth, availableHeight, options = {}) {
  const value = String(text || '');
  if (!value.trim()) return null;
  const averageGlyphWidth = Number.isFinite(options.averageGlyphWidth) ? options.averageGlyphWidth : 5;
  const fontSize = Number.isFinite(options.fontSize) ? options.fontSize : 8;
  const measuredWidth = value.length * averageGlyphWidth;
  const measuredHeight = fontSize + 2;
  const tolerance = 1.5;
  return {
    textLength: value.length,
    availableWidth: round(availableWidth),
    availableHeight: round(availableHeight),
    measuredWidth: round(measuredWidth),
    measuredHeight: round(measuredHeight),
    fitsWidth: measuredWidth <= availableWidth + tolerance,
    fitsHeight: measuredHeight <= availableHeight + tolerance,
    evidence: 'estimated-canvas-text'
  };
}

function graphThreatEvidence(metric) {
  const chaser = metric?.chaser || null;
  return {
    label: stringOrNull(metric?.label),
    state: stringOrNull(metric?.state),
    stateLabel: stringOrNull(metric?.stateLabel),
    focusGapChangeSeconds: numberOrNull(metric?.focusGapChangeSeconds),
    chaser: chaser ? {
      carIdx: numberOrNull(chaser?.carIdx),
      label: stringOrNull(chaser?.label),
      gainSeconds: numberOrNull(chaser?.gainSeconds)
    } : null
  };
}

function inputEvidence(inputs, layout, scaleContext = null) {
  const canvasBounds = findElementBounds(layout, 'input-graph', 'input-graph')
    || findElementBounds(layout, 'graph-canvas', 'input-graph');
  const railBounds = findElementBounds(layout, 'input-rail', 'input-rail');
  const gridLines = canvasBounds ? inputGridLines(canvasBounds) : [];
  const series = canvasBounds ? inputTraceSeries(inputs, canvasBounds, scaleContext) : [];
  return {
    hasContent: booleanOrNull(inputs?.hasContent),
    hasGraph: booleanOrNull(inputs?.hasGraph),
    hasRail: booleanOrNull(inputs?.hasRail),
    isAvailable: booleanOrNull(inputs?.isAvailable),
    sampleIntervalMilliseconds: numberOrNull(inputs?.sampleIntervalMilliseconds),
    maximumTracePoints: numberOrNull(inputs?.maximumTracePoints),
    tracePointCount: arrayLength(inputs?.trace),
    grid: gridLines,
    series,
    graph: canvasBounds ? {
      bounds: canvasBounds,
      gridLines,
      series
    } : null,
    rail: railBounds ? inputRailEvidence(layout, railBounds) : null
  };
}

function inputRailEvidence(layout, railBounds) {
  const groups = elementsForRole(layout, 'input-rail-group')
    .filter((element) => rectIntersects(element.bounds, railBounds))
    .sort(compareBounds)
    .map((element, index) => ({
      index,
      role: element.role || null,
      kind: inputRailGroupKind(element),
      text: stringOrNull(element.text),
      bounds: element.bounds || null,
      styles: element.styles || null
    }));

  return {
    bounds: railBounds,
    railWidth: railBounds.width,
    groups,
    items: inputRailItems(layout, railBounds)
  };
}

function inputRailItems(layout, railBounds) {
  return elementsForRole(layout, 'input-item')
    .filter((element) => rectIntersects(element.bounds, railBounds))
    .sort(compareBounds)
    .map((element, index) => {
      const children = inputRailItemChildren(layout, element.bounds);
      const track = children.find((child) => child.role === 'input-bar-track') || null;
      const fill = children.find((child) => child.role === 'input-bar-fill') || null;
      return {
        index,
        kind: inputRailItemKind(element, children),
        role: element.role || null,
        className: element.className || null,
        text: stringOrNull(element.text),
        bounds: element.bounds || null,
        foreground: element.styles?.color || null,
        background: element.styles?.backgroundColor || null,
        fillRatio: track?.bounds && fill?.bounds
          ? round(numberOr(fill.bounds.width, 0) / Math.max(1, numberOr(track.bounds.width, 0)))
          : null,
        children
      };
    });
}

function inputRailItemChildren(layout, itemBounds) {
  const childRoles = new Set([
    'input-bar-label',
    'input-bar-track',
    'input-bar-fill',
    'input-bar-value',
    'input-readout-label',
    'input-readout-value',
    'input-wheel-label',
    'input-wheel-value',
    'input-wheel-svg',
    'input-wheel-shape'
  ]);
  const elements = Array.isArray(layout?.elements) ? layout.elements : [];
  return elements
    .filter((element) => childRoles.has(element.role) && rectIntersects(element.bounds, itemBounds))
    .sort(compareBounds)
    .map((element, index) => ({
      index,
      role: element.role || null,
      kind: inputRailChildKind(element),
      tag: element.tag || null,
      text: stringOrNull(element.text),
      bounds: element.bounds || null,
      foreground: element.styles?.color || null,
      background: element.styles?.backgroundColor || null,
      fill: element.styles?.fill || null,
      stroke: element.styles?.stroke || null,
      opacity: element.styles?.opacity || null,
      styles: element.styles || null
    }));
}

function inputRailItemKind(element, children) {
  const className = String(element?.className || '');
  const classNames = className.split(/\s+/);
  const label = normalizeEvidenceText(children.find((child) => child.role?.endsWith('-label'))?.text);
  if (classNames.includes('input-wheel')) return 'SteeringWheel';
  if (classNames.includes('input-bar')) {
    if (label === 'thr') return 'Throttle';
    if (label === 'brk' || label === 'abs') return 'Brake';
    if (label === 'clt') return 'Clutch';
    return 'InputBar';
  }
  if (classNames.includes('input-readout')) {
    if (label === 'gear') return 'Gear';
    if (label === 'spd') return 'Speed';
    return 'InputReadout';
  }
  return 'InputRailItem';
}

function inputRailChildKind(element) {
  const role = String(element?.role || '');
  if (role.includes('label')) return 'Label';
  if (role.includes('value')) return 'Value';
  if (role.includes('track')) return 'Track';
  if (role.includes('fill')) return 'Fill';
  if (role.includes('svg')) return 'WheelSvg';
  if (role.includes('shape')) return 'WheelShape';
  return null;
}

function inputRailGroupKind(element) {
  const classNames = String(element?.className || '').split(/\s+/);
  if (classNames.includes('input-bars')) return 'Bars';
  if (classNames.includes('input-readouts')) return 'Readouts';
  return 'Group';
}

function inputGridLines(bounds) {
  return [1, 2, 3].map((step) => {
    const y = bounds.y + bounds.height * step / 4;
    return {
      kind: 'input-grid',
      start: { x: round(bounds.x), y: round(y) },
      end: { x: round(bounds.x + bounds.width), y: round(y) },
      color: 'rgba(140, 174, 212, 0.18)',
      strokeWidth: 1
    };
  });
}

function inputTraceSeries(inputs, bounds, scaleContext = null) {
  const trace = Array.isArray(inputs?.trace) ? inputs.trace : [];
  const series = [];
  const renderScale = effectiveRenderScale(scaleContext);
  addTrace(Boolean(inputs?.showThrottleTrace), 'throttle', '#62ff9f', 'throttle', 2);
  addTrace(Boolean(inputs?.showBrakeTrace), 'brake', '#ff6274', 'brake', 2);
  addTrace(Boolean(inputs?.showClutchTrace), 'clutch', '#00e8ff', 'clutch', 2);
  if (inputs?.showBrakeTrace === true && trace.length >= 2) {
    const curves = [];
    for (let index = 1; index < trace.length; index += 1) {
      if (trace[index]?.brakeAbsActive !== true) continue;
      const start = inputTracePoint(trace[index - 1]?.brake, index - 1, trace.length, bounds);
      const end = inputTracePoint(trace[index]?.brake, index, trace.length, bounds);
      curves.push({ start, control1: start, control2: end, end });
    }
    if (curves.length) {
      series.push({ kind: 'brake-abs', color: '#ffd15b', strokeWidth: scaleScalarEvidence(3, renderScale), pointCount: 0, curveCount: curves.length, points: [], curves });
    }
  }
  return series;

  function addTrace(enabled, kind, color, key, strokeWidth) {
    if (!enabled) return;
    if (trace.length < 2) {
      const y = bounds.y + bounds.height / 2;
      const start = { x: round(bounds.x + 8), y: round(y) };
      const end = { x: round(bounds.x + bounds.width - 8), y: round(y) };
      const curves = [{ start, control1: start, control2: end, end }];
      series.push({ kind, color: colorWithAlpha(color, 0.24), strokeWidth: scaleScalarEvidence(strokeWidth, renderScale), pointCount: 0, curveCount: curves.length, points: [], curves });
      return;
    }
    const points = trace.map((point, index) => inputTracePoint(point?.[key], index, trace.length, bounds));
    const curves = smoothTraceCurves(points);
    series.push({ kind, color, strokeWidth: scaleScalarEvidence(strokeWidth, renderScale), pointCount: points.length, curveCount: curves.length, points, curves });
  }
}

function browserGapGraphLayout(width, height, graph = null) {
  const axisWidth = gapGeometryNumber('axisWidth', 58);
  const xAxisHeight = gapGeometryNumber('xAxisHeight', 17);
  const labelLaneWidth = gapGeometryNumber('endpointLabelLaneWidth', 38);
  const metricsWidth = gapMetricsTableWidth(width, graph);
  const plotHeight = Math.max(40, height - xAxisHeight);
  const metricsRect = graph?.showGraph === false && metricsWidth > 0
    ? graphMetricOnlyRect(width, height)
    : metricsWidth > 0
    ? { x: width - metricsWidth, y: 0, width: metricsWidth, height: plotHeight }
    : null;
  const chartRight = metricsRect ? metricsRect.x - gapGeometryNumber('metricsTableGap', 10) : width - 4;
  const labelLane = { x: chartRight - labelLaneWidth, y: 0, width: labelLaneWidth, height: plotHeight };
  const plot = { x: axisWidth, y: 0, width: Math.max(40, labelLane.x - axisWidth), height: plotHeight };
  const axis = { x: 0, y: 0, width: axisWidth - 8, height: plotHeight };
  return { plot, axis, labelLane, metricsRect };
}

function graphMetricOnlyRect(width, height) {
  if (gapGraphGeometry.metricOnlyUsesFullFrame !== false) {
    return { x: 0, y: 0, width, height };
  }

  return { x: 0, y: 0, width, height: Math.max(1, height - gapGeometryNumber('xAxisHeight', 17)) };
}

function gapMetricsTableWidth(width, graph = null) {
  if (graph?.showTrendMetrics === false) return 0;
  if (graph?.showGraph === false) return width;
  const metricsWidth = gapGeometryNumber('metricsTableWidth', 220);
  const availableAfterTable = width
    - gapGeometryNumber('axisWidth', 58)
    - gapGeometryNumber('endpointLabelLaneWidth', 38)
    - gapGeometryNumber('metricsTableGap', 10)
    - metricsWidth;
  return availableAfterTable >= gapGeometryNumber('metricsMinimumPlotWidth', 260) ? metricsWidth : 0;
}

function graphGridLines(graph, scale, plot, maxGapSeconds, canvasBounds) {
  const lines = [
    graphLine('axis-top', plot.x, plot.y, plot.x + plot.width, plot.y, 'rgba(140, 174, 212, 0.24)', 1, canvasBounds),
    graphLine('axis-bottom', plot.x, plot.y + plot.height, plot.x + plot.width, plot.y + plot.height, 'rgba(140, 174, 212, 0.24)', 1, canvasBounds)
  ];

  if (scale?.isFocusRelative === true) {
    const referenceY = plot.y + plot.height * 0.56;
    lines.push(graphLine('focus-reference', plot.x, referenceY, plot.x + plot.width, referenceY, 'rgba(98, 255, 159, 0.43)', 1.2, canvasBounds));
    const aheadStep = niceGridStep(numberOr(scale?.aheadSeconds, 1) / 2);
    for (let value = aheadStep; value < numberOr(scale?.aheadSeconds, 0); value += aheadStep) {
      const y = gapDeltaToY(-value, scale, plot);
      lines.push(graphLine('focus-ahead-grid', plot.x, y, plot.x + plot.width, y, 'rgba(140, 174, 212, 0.18)', 1, canvasBounds));
    }

    const behindStep = niceGridStep(numberOr(scale?.behindSeconds, 1) / 2);
    for (let value = behindStep; value < numberOr(scale?.behindSeconds, 0); value += behindStep) {
      const y = gapDeltaToY(value, scale, plot);
      lines.push(graphLine('focus-behind-grid', plot.x, y, plot.x + plot.width, y, 'rgba(140, 174, 212, 0.18)', 1, canvasBounds));
    }

    return lines;
  }

  const step = niceGridStep(maxGapSeconds / 4);
  for (let value = step; value < maxGapSeconds; value += step) {
    const y = gapToY(value, maxGapSeconds, plot);
    lines.push(graphLine('gap-grid', plot.x, y, plot.x + plot.width, y, 'rgba(140, 174, 212, 0.18)', 1, canvasBounds));
  }

  const lapSeconds = Number(graph?.lapReferenceSeconds);
  if (Number.isFinite(lapSeconds) && lapSeconds >= 20 && maxGapSeconds >= lapSeconds * 0.85) {
    for (let lap = 1; lap * lapSeconds < maxGapSeconds; lap += 1) {
      const y = gapToY(lap * lapSeconds, maxGapSeconds, plot);
      lines.push(graphLine('gap-lap-reference', plot.x, y, plot.x + plot.width, y, 'rgba(255, 247, 255, 0.58)', 1.2, canvasBounds));
    }
  }

  return lines;
}

function graphLine(kind, x1, y1, x2, y2, color, strokeWidth, canvasBounds) {
  return {
    kind,
    start: offsetPoint(canvasBounds, { x: x1, y: y1 }),
    end: offsetPoint(canvasBounds, { x: x2, y: y2 }),
    color,
    strokeWidth
  };
}

function graphPoint(graph, scale, plot, maxGapSeconds, axisSeconds, gapSeconds) {
  const x = axisToX(graph, plot, axisSeconds);
  const y = scale?.isFocusRelative === true
    ? gapDeltaToY(gapSeconds - referenceGapAt(scale.referencePoints || [], axisSeconds), scale, plot)
    : gapToY(gapSeconds, maxGapSeconds, plot);
  return { x, y };
}

function axisToX(graph, plot, axisSeconds) {
  const domain = graphDomain(graph);
  const ratio = (axisSeconds - domain.start) / Math.max(1, domain.end - domain.start);
  return plot.x + Math.max(0, Math.min(1, ratio)) * plot.width;
}

function gapToY(gapSeconds, maxGapSeconds, plot) {
  return plot.y + Math.max(0, Math.min(1, gapSeconds / Math.max(1, maxGapSeconds))) * plot.height;
}

function niceGridStep(value) {
  if (!Number.isFinite(value) || value <= 0.25) return 0.25;
  const magnitude = 10 ** Math.floor(Math.log10(value));
  const normalized = value / magnitude;
  for (const step of [1, 2, 2.5, 5, 10]) {
    if (normalized <= step) return step * magnitude;
  }
  return 10 * magnitude;
}

function gapDeltaToY(deltaSeconds, scale, plot) {
  const referenceY = plot.y + plot.height * 0.56;
  if (deltaSeconds < 0) {
    const ratio = Math.max(0, Math.min(1, Math.abs(deltaSeconds) / Math.max(1, numberOr(scale?.aheadSeconds, 1))));
    return referenceY - ratio * Math.max(1, referenceY - (plot.y + 18));
  }
  const ratio = Math.max(0, Math.min(1, deltaSeconds / Math.max(1, numberOr(scale?.behindSeconds, 1))));
  return referenceY + ratio * Math.max(1, plot.y + plot.height - 8 - referenceY);
}

function referenceGapAt(points, axisSeconds) {
  const ordered = (Array.isArray(points) ? points : [])
    .filter((point) => Number.isFinite(point?.axisSeconds) && Number.isFinite(point?.gapSeconds))
    .sort((a, b) => a.axisSeconds - b.axisSeconds);
  if (!ordered.length) return 0;
  if (axisSeconds <= ordered[0].axisSeconds) return ordered[0].gapSeconds;
  const last = ordered[ordered.length - 1];
  if (axisSeconds >= last.axisSeconds) return last.gapSeconds;
  const afterIndex = ordered.findIndex((point) => point.axisSeconds >= axisSeconds);
  const after = ordered[Math.max(0, afterIndex)];
  const before = ordered[Math.max(0, afterIndex - 1)];
  const span = after.axisSeconds - before.axisSeconds;
  if (span <= 0.001) return before.gapSeconds;
  const ratio = Math.max(0, Math.min(1, (axisSeconds - before.axisSeconds) / span));
  return before.gapSeconds + (after.gapSeconds - before.gapSeconds) * ratio;
}

function graphDomain(graph) {
  const start = numberOr(graph?.startSeconds, 0);
  const end = Math.max(start + 1, numberOr(graph?.endSeconds, start + 1));
  return { start, end };
}

function graphSeriesColor(series, index, threatCarIdx) {
  if (Number.isFinite(Number(threatCarIdx)) && Number(series?.carIdx) === Number(threatCarIdx)) return '#ff6274';
  if (series?.isReference) return '#00e8ff';
  if (series?.isClassLeader) return '#fff7ff';
  return ['#ffd15b', '#62ff9f', '#ff2aa7'][index % 3];
}

function graphSeriesAlphaMultiplier(series, threatCarIdx) {
  return series?.isClassLeader || series?.isReference || (Number.isFinite(Number(threatCarIdx)) && Number(series?.carIdx) === Number(threatCarIdx)) ? 1 : 0.48;
}

function weatherColor(condition) {
  if (condition === 2 || String(condition).toLowerCase() === 'damp') return 'rgba(75, 170, 205, 0.08)';
  if (condition === 3 || String(condition).toLowerCase() === 'wet') return 'rgba(70, 135, 230, 0.13)';
  if (condition === 4 || String(condition).toLowerCase() === 'declaredwet' || String(condition).toLowerCase() === 'declared-wet') return 'rgba(78, 142, 238, 0.17)';
  return null;
}

function inputTracePoint(value, index, count, bounds) {
  return {
    x: round(bounds.x + index / Math.max(1, count - 1) * bounds.width),
    y: round(bounds.y + bounds.height - clamp01(Number(value)) * bounds.height)
  };
}

function smoothTraceCurves(points) {
  const curves = [];
  for (let index = 0; index < points.length - 1; index += 1) {
    const p0 = index === 0 ? points[index] : points[index - 1];
    const p1 = points[index];
    const p2 = points[index + 1];
    const p3 = index + 2 < points.length ? points[index + 2] : p2;
    const control1 = {
      x: round(p1.x + (p2.x - p0.x) / 6),
      y: round(clampSmoothTraceControlY(p1.y + (p2.y - p0.y) / 6, p1.y, p2.y))
    };
    const control2 = {
      x: round(p2.x - (p3.x - p1.x) / 6),
      y: round(clampSmoothTraceControlY(p2.y - (p3.y - p1.y) / 6, p1.y, p2.y))
    };
    curves.push({ start: p1, control1, control2, end: p2 });
  }
  return curves;
}

function clampSmoothTraceControlY(value, segmentStartY, segmentEndY) {
  return Math.max(Math.min(segmentStartY, segmentEndY), Math.min(Math.max(segmentStartY, segmentEndY), value));
}

function graphMetricValueText(metric) {
  const state = String(metric?.state || '').toLowerCase();
  if (state === 'pit') return pitSecondsText(metric?.comparisonPit);
  if (state === 'pitlap') return pitLapText(metric?.comparisonPit);
  if (state === 'tire') return tireText(metric?.comparisonTire);
  if (state === 'stint' || state === 'last' || state === 'status') return stringOrNull(metric?.comparisonText) || '--';
  if (state === 'ready' && Number.isFinite(Number(metric?.focusGapChangeSeconds))) return formatChangeSeconds(-Number(metric.focusGapChangeSeconds));
  if (state === 'ready' && stringOrNull(metric?.stateLabel)) return stringOrNull(metric.stateLabel);
  if (state === 'warming') return stringOrNull(metric?.stateLabel) || '--';
  if (state === 'leaderchanged') return 'leader';
  return '--';
}

function graphMetricChaserText(metric) {
  const state = String(metric?.state || '').toLowerCase();
  if (state === 'pit') return pitSecondsText(metric?.threatPit);
  if (state === 'pitlap') return pitLapText(metric?.threatPit);
  if (state === 'tire') return tireText(metric?.threatTire);
  if (state === 'stint' || state === 'last' || state === 'status') return stringOrNull(metric?.threatText) || '--';
  if (state === 'ready' && metric?.chaser) {
    return `${metric.chaser.label || `#${metric.chaser.carIdx ?? '--'}`} ${formatChangeSeconds(-Number(metric.chaser.gainSeconds))}`;
  }
  if (state === 'leaderchanged') return 'reset';
  return '--';
}

function pitSecondsText(pit) {
  const seconds = Number(pit?.seconds);
  if (!Number.isFinite(seconds)) return '--';
  return seconds >= 60 ? `${Math.floor(seconds / 60)}:${Math.round(seconds % 60).toString().padStart(2, '0')}` : `${Math.round(seconds)}s`;
}

function pitLapText(pit) {
  const lap = Number(pit?.lap);
  return Number.isFinite(lap) && lap > 0 ? `L${lap}` : '--';
}

function tireText(tire) {
  return stringOrNull(tire?.shortLabel) || stringOrNull(tire?.label) || '--';
}

function formatChangeSeconds(value) {
  if (!Number.isFinite(value)) return '--';
  if (Math.abs(value) < 0.05) return '0.0';
  return `${value > 0 ? '+' : ''}${value.toFixed(1)}`;
}

function findElementBounds(layout, role, classToken) {
  const elements = Array.isArray(layout?.elements) ? layout.elements : [];
  const element = elements.find((item) =>
    item?.role === role
    && (!classToken || String(item?.className || '').split(/\s+/).includes(classToken)));
  return element?.bounds || null;
}

function offsetRect(offset, rect) {
  return {
    x: round(offset.x + rect.x),
    y: round(offset.y + rect.y),
    width: round(rect.width),
    height: round(rect.height)
  };
}

function offsetPoint(offset, point) {
  return {
    x: round(offset.x + point.x),
    y: round(offset.y + point.y)
  };
}

function colorWithAlpha(hex, alpha) {
  const value = String(hex || '').replace('#', '');
  if (!/^[0-9a-f]{6}$/i.test(value)) return hex;
  const red = Number.parseInt(value.slice(0, 2), 16);
  const green = Number.parseInt(value.slice(2, 4), 16);
  const blue = Number.parseInt(value.slice(4, 6), 16);
  return `rgba(${red}, ${green}, ${blue}, ${round(alpha)})`;
}

function stringOrNull(value) {
  const text = typeof value === 'string' ? value.trim() : '';
  return text || null;
}

function round(value) {
  return Math.round(Number(value || 0) * 1000) / 1000;
}

function numberOr(...values) {
  for (const value of values) {
    const number = Number(value);
    if (Number.isFinite(number)) return number;
  }
  return 0;
}

function geometryNumber(...values) {
  return numberOr(...values);
}

function clamp01(value) {
  return Number.isFinite(value) ? Math.max(0, Math.min(1, value)) : 0;
}

function booleanOrNull(value) {
  return typeof value === 'boolean' ? value : null;
}

function numberOrNull(value) {
  if (value === null || value === undefined || value === '') {
    return null;
  }
  const number = Number(value);
  return Number.isFinite(number) ? number : null;
}

function arrayLength(value) {
  return Array.isArray(value) ? value.length : 0;
}

function modelHeaderItems(model) {
  if (!model || !Array.isArray(model.headerItems)) {
    return [];
  }

  return model.headerItems.map((item) => ({
    key: stringOrNull(item?.key),
    value: stringOrNull(item?.value),
    tone: stringOrNull(item?.tone)
  }));
}

function modelRowCount(model, layout = null) {
  if (!model || typeof model !== 'object') {
    return 0;
  }
  if (stringOrNull(model.bodyKind) === 'stream-chat') {
    return elementsForRole(layout, 'chat-line').length;
  }
  if (Array.isArray(model.rows)) {
    return model.rows.length;
  }
  if (Array.isArray(model.streamChat?.rows)) {
    return model.streamChat.rows.length;
  }
  return 0;
}

function inspectPng(path, minBytes) {
  if (!existsSync(path)) {
    throw new Error(`Screenshot missing: ${path}`);
  }
  const stats = statSync(path);
  if (stats.size < minBytes) {
    throw new Error(`Screenshot too small: ${path} (${stats.size} bytes)`);
  }

  const data = readFileSync(path);
  const pngSignature = '89504e470d0a1a0a';
  if (data.subarray(0, 8).toString('hex') !== pngSignature) {
    throw new Error(`Screenshot is not a PNG: ${path}`);
  }

  const width = data.readUInt32BE(16);
  const height = data.readUInt32BE(20);
  if (width <= 0 || height <= 0) {
    throw new Error(`Screenshot has invalid dimensions: ${path} (${width}x${height})`);
  }

  return {
    width,
    height,
    bytes: stats.size
  };
}

function startReviewServer(port) {
  const child = spawn(
    process.execPath,
    [resolve(repoRoot, 'tools/browser-review/server.mjs')],
    {
      cwd: repoRoot,
      env: {
        ...process.env,
        TMR_BROWSER_REVIEW_PORT: String(port),
        ...(args.pitWallReplay ? { TMR_BROWSER_REVIEW_MODEL_REPLAY_ROOT: resolve(args.pitWallReplay) } : {})
      },
      stdio: ['ignore', 'pipe', 'pipe']
    });

  child.stdout.on('data', (chunk) => {
    if (args.verbose) {
      process.stderr.write(chunk);
    }
  });
  child.stderr.on('data', (chunk) => process.stderr.write(chunk));
  child.on('exit', (code, signal) => {
    if (code !== null && code !== 0) {
      process.stderr.write(`Browser review server exited with code ${code}\n`);
    } else if (signal && signal !== 'SIGTERM') {
      process.stderr.write(`Browser review server exited with signal ${signal}\n`);
    }
  });

  return child;
}

async function waitForServer(url) {
  const deadline = Date.now() + 10_000;
  let lastError = null;

  while (Date.now() < deadline) {
    try {
      const response = await fetch(url);
      if (response.ok) {
        return;
      }
      lastError = new Error(`${response.status} ${response.statusText}`);
    } catch (error) {
      lastError = error;
    }

    await new Promise((resolveTimer) => setTimeout(resolveTimer, 150));
  }

  throw new Error(`Timed out waiting for browser review server at ${url}: ${formatError(lastError)}`);
}

function parseArgs(values) {
  const parsed = {
    baseUrl: '',
    output: '',
    port: 0,
    settleMilliseconds: null,
    pitWallReplay: '',
    frame: null,
    surface: 'browser-review',
    verbose: false
  };

  for (let index = 0; index < values.length; index++) {
    const value = values[index];
    if (value === '--base-url') {
      parsed.baseUrl = requiredValue(values, ++index, value);
    } else if (value === '--output') {
      parsed.output = requiredValue(values, ++index, value);
    } else if (value === '--port') {
      parsed.port = Number.parseInt(requiredValue(values, ++index, value), 10);
    } else if (value === '--settle-ms') {
      parsed.settleMilliseconds = Number.parseInt(requiredValue(values, ++index, value), 10);
    } else if (value === '--pit-wall-replay') {
      parsed.pitWallReplay = requiredValue(values, ++index, value);
    } else if (value === '--frame') {
      parsed.frame = requiredValue(values, ++index, value);
    } else if (value === '--surface') {
      parsed.surface = requiredValue(values, ++index, value);
    } else if (value === '--verbose') {
      parsed.verbose = true;
    } else {
      throw new Error(`Unknown argument: ${value}`);
    }
  }

  if (parsed.port && !Number.isFinite(parsed.port)) {
    throw new Error('Invalid --port value.');
  }
  if (parsed.settleMilliseconds !== null && !Number.isFinite(parsed.settleMilliseconds)) {
    throw new Error('Invalid --settle-ms value.');
  }
  if (!['browser-review', 'localhost', 'all'].includes(parsed.surface)) {
    throw new Error('Invalid --surface value. Expected browser-review, localhost, or all.');
  }

  return parsed;
}

function defaultOutputFor(surface) {
  if (surface === 'localhost') {
    return 'artifacts/localhost-screenshots';
  }
  if (surface === 'all') {
    return 'artifacts/browser-localhost-screenshots';
  }
  return 'artifacts/browser-review-screenshots';
}

function serverProbePath(surface) {
  return surface === 'localhost'
    ? '/overlays/standings?preview=race'
    : '/review/app';
}

function requiredValue(values, index, flag) {
  const value = values[index];
  if (!value || value.startsWith('--')) {
    throw new Error(`${flag} requires a value.`);
  }
  return value;
}

function stripTrailingSlash(value) {
  return String(value || '').replace(/\/+$/, '');
}

function normalizeUnitSystem(value) {
  return String(value || '').trim().toLowerCase() === 'imperial'
    ? 'Imperial'
    : 'Metric';
}

function formatError(error) {
  return error instanceof Error ? error.message : String(error || 'unknown error');
}
