import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
export const browserAssetRoot = resolve(repoRoot, 'src/TmrOverlay.App/Overlays/BrowserSources/Assets');

const trackMapLapGroupFixture = JSON.parse(readFileSync(
  resolve(repoRoot, 'fixtures/screenshot-scenarios/track-map-lap-groups.json'), 'utf8'));

export const trackMapPitRejoinFixture = JSON.parse(readFileSync(
  resolve(repoRoot, 'fixtures/screenshot-scenarios/track-map-pit-rejoin.json'), 'utf8'));

export const carRaceControlPenaltyFixture = JSON.parse(readFileSync(
  resolve(repoRoot, 'fixtures/screenshot-scenarios/car-race-control-penalty.json'), 'utf8'));

export const pages = {
  standings: pageDefinition('standings', 'Standings', '/overlays/standings', {
    bodyClass: 'standings-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/standings',
    settingsRoute: '/api/standings',
    settingsProperty: 'standingsSettings'
  }),
  relative: pageDefinition('relative', 'Relative', '/overlays/relative', {
    bodyClass: 'relative-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/relative',
    settingsRoute: '/api/relative',
    settingsProperty: 'relativeSettings'
  }),
  'fuel-calculator': pageDefinition('fuel-calculator', 'Fuel Calculator', '/overlays/fuel-calculator', {
    aliases: ['/overlays/calculator'],
    bodyClass: 'fuel-calculator-page metric-telemetry-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/fuel-calculator'
  }),
  'session-weather': pageDefinition('session-weather', 'Session / Weather', '/overlays/session-weather', {
    bodyClass: 'session-weather-page metric-telemetry-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/session-weather'
  }),
  'pit-service': pageDefinition('pit-service', 'Pit Service', '/overlays/pit-service', {
    bodyClass: 'pit-service-page metric-telemetry-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/pit-service'
  }),
  'input-state': pageDefinition('input-state', 'Inputs', '/overlays/input-state', {
    aliases: ['/overlays/inputs'],
    bodyClass: 'input-state-page',
    renderWhenTelemetryUnavailable: true,
    fadeWhenTelemetryUnavailable: true,
    refreshIntervalMilliseconds: 33,
    modelRoute: '/api/overlay-model/input-state',
    settingsRoute: '/api/input-state',
    settingsProperty: 'inputStateSettings'
  }),
  'car-radar': pageDefinition('car-radar', 'Car Radar', '/overlays/car-radar', {
    bodyClass: 'car-radar-page',
    renderWhenTelemetryUnavailable: true,
    fadeWhenTelemetryUnavailable: true,
    refreshIntervalMilliseconds: 100,
    modelRoute: '/api/overlay-model/car-radar'
  }),
  'gap-to-leader': pageDefinition('gap-to-leader', 'Gap To Leader', '/overlays/gap-to-leader', {
    bodyClass: 'gap-to-leader-page',
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/gap-to-leader'
  }),
  'track-map': pageDefinition('track-map', 'Track Map', '/overlays/track-map', {
    bodyClass: 'track-map-page',
    renderWhenTelemetryUnavailable: true,
    fadeWhenTelemetryUnavailable: true,
    refreshIntervalMilliseconds: 100,
    modelRoute: '/api/overlay-model/track-map',
    settingsRoute: '/api/track-map',
    settingsProperty: 'trackMapSettings'
  }),
  flags: pageDefinition('flags', 'Flags', '/overlays/flags', {
    bodyClass: 'flags-page',
    renderWhenTelemetryUnavailable: true,
    fadeWhenTelemetryUnavailable: true,
    modelRoute: '/api/overlay-model/flags'
  }),
  'pit-wall': pageDefinition('pit-wall', 'Pit Wall', '/overlays/pit-wall', {
    bodyClass: 'pit-wall-page',
    renderWhenTelemetryUnavailable: true,
    refreshIntervalMilliseconds: 500,
    modelRoute: '/api/overlay-model/pit-wall'
  }),
  'garage-cover': pageDefinition('garage-cover', 'Garage Cover', '/overlays/garage-cover', {
    bodyClass: 'garage-cover-page',
    renderWhenTelemetryUnavailable: true,
    fadeWhenTelemetryUnavailable: false,
    modelRoute: '/api/overlay-model/garage-cover',
    settingsRoute: '/api/garage-cover',
    settingsProperty: 'garageCover'
  }),
  'stream-chat': pageDefinition('stream-chat', 'Stream Chat', '/overlays/stream-chat', {
    bodyClass: 'stream-chat-page',
    requiresTelemetry: false,
    modelRoute: '/api/overlay-model/stream-chat',
    settingsRoute: '/api/stream-chat',
    settingsProperty: 'streamChat'
  })
};

const opacityExcludedOverlayIds = new Set([
  'car-radar',
  'flags',
  'garage-cover',
  'track-map'
]);

export function browserOverlayPages() {
  return Object.values(pages);
}

export function browserOverlayPage(nameOrRoute) {
  const normalized = normalizeRoute(nameOrRoute);
  const page = pages[nameOrRoute]
    || Object.values(pages).find((candidate) =>
      candidate.page.id === nameOrRoute
      || candidate.route === normalized
      || candidate.aliases.includes(normalized));
  if (!page) {
    throw new Error(`Unknown browser overlay page: ${nameOrRoute}`);
  }

  return page;
}

export function renderOverlayIndexHtml(port = 8765) {
  const links = [
    '<a href="/review/app">Settings App Review</a>',
    '<a href="/review/settings/general">Settings - General</a>',
    '<a href="/review/installer">Windows Installer Review</a>',
    ...Object.values(pages)
    .map((page) => `<a href="${page.route}">${page.title}</a>`)
  ].join('\n');
  return assetText('templates/index.html')
    .replaceAll('{{INDEX_TITLE}}', 'TMR Browser Review')
    .replace('{{INDEX_DESCRIPTION}}', 'Review Pit Wall and individual panel renderers on localhost port {{PORT}}.')
    .replace('{{PORT}}', String(port))
    .replace('{{LINKS}}', links)
    .replace('{{INDEX_CSS}}', assetText('styles/index.css'));
}

export function renderInstallerReviewHtml({ menuId = 'welcome' } = {}) {
  const normalizedMenuId = normalizeInstallerMenuId(menuId);
  const installerCss = assetText('styles/installer-review.css');
  const welcome = installerWelcomeContent();
  const windowHtml = installerWindowHtml(normalizedMenuId, welcome);

  return assetText('templates/installer-review.html')
    .replace('{{TITLE}}', 'Tech Mates Racing Overlay Setup')
    .replace('{{INSTALLER_CSS}}', installerCss)
    .replace('{{MENU_ID}}', normalizedMenuId)
    .replace('{{MENU_LINKS}}', installerMenuLinks(normalizedMenuId))
    .replace('{{INSTALLER_HTML}}', windowHtml);
}

export function renderSettingsGeneralReviewHtml({ previewMode = 'off', reviewState = null } = {}) {
  return renderSettingsReviewHtml({
    previewMode,
    selectedTab: 'general',
    selectedRegion: 'general',
    reviewState
  });
}

export function renderAppValidatorReviewHtml({ previewMode = 'off', selectedTab = 'general', selectedRegion = 'general', reviewState = null, reviewComponent = null } = {}) {
  return renderSettingsReviewHtml({
    previewMode,
    selectedTab,
    selectedRegion,
    reviewState,
    reviewComponent
  });
}

function normalizeInstallerMenuId(value) {
  const normalized = String(value || '').trim().toLowerCase();
  if (normalized === 'options' || normalized === 'install-options') {
    return 'installer-page-02';
  }
  return installerMenuDefinitions().some((menu) => menu.id === normalized) ? normalized : 'welcome';
}

function installerMenuDefinitions() {
  return [
    { id: 'welcome', label: 'Welcome' },
    { id: 'installer-page-02', label: 'Install Scope' },
    { id: 'ready-to-install', label: 'Ready' },
    { id: 'cancel-confirm', label: 'Cancel' }
  ];
}

function installerMenuLinks(activeMenuId) {
  return installerMenuDefinitions()
    .map((menu) => {
      const current = menu.id === activeMenuId ? ' aria-current="page"' : '';
      return `<a class="installer-review-link" href="/review/installer?menu=${menu.id}"${current}>${menu.label}</a>`;
    })
    .join('');
}

function installerWindowHtml(menuId, welcome) {
  if (menuId === 'cancel-confirm') {
    return installerCancelConfirmWindowHtml();
  }

  const dialogUri = assetDataUri('assets/brand/TMRMsiLogo.bmp', 'image/bmp');
  const logoUri = assetDataUri('assets/brand/TMRLogo.png', 'image/png');
  const bannerUri = assetDataUri('assets/brand/TMRMsiBanner.bmp', 'image/bmp');
  const menu = installerMenuModel(menuId, welcome);
  return `
    <section class="installer-window" data-menu-id="${escapeAttribute(menu.id)}" aria-label="Tech Mates Racing Overlay Setup">
      <header class="installer-titlebar">
        <img class="installer-titlebar-icon" src="${logoUri}" alt="" aria-hidden="true">
        <span class="installer-titlebar-title">Tech Mates Racing Overlay Setup</span>
      </header>
      <div class="installer-body ${menu.visual === 'splash' ? 'with-splash' : 'with-banner'}">
        ${menu.visual === 'splash' ? installerDialogBitmapHtml(dialogUri) : installerBannerHtml(bannerUri)}
        <main class="installer-content">
          <h1 class="installer-heading">${escapeMarkup(menu.heading)}</h1>
          <div class="installer-copy">${menu.bodyHtml}</div>
        </main>
      </div>
      <footer class="installer-footer">
        ${installerButton('&Back', menu.backHref, { disabled: menu.backDisabled })}
        ${installerButton(menu.nextLabel, menu.nextHref, { primary: true, disabled: menu.nextDisabled })}
        ${installerButton('Cancel', '/review/installer?menu=cancel-confirm')}
      </footer>
    </section>`;
}

function installerMenuModel(menuId, welcome) {
  if (menuId === 'installer-page-02') {
    return {
      id: menuId,
      visual: 'banner',
      heading: 'Installation Scope',
      bodyHtml: `
        <p class="installer-text installer-subtitle">Choose the installation scope and folder</p>
        <div class="installer-maintenance-options">
          ${installerMaintenanceOption('Install &just for you (David)', 'Tech Mates Racing Overlay will be installed in a per-user folder and be available just for your user account. You do not need local Administrator privileges.', true)}
          ${installerMaintenanceOption('Install for all users of this &machine', 'Tech Mates Racing Overlay will be installed in a per-machine folder by default and be available for all users. You can change the default installation folder. You must have local Administrator privileges.')}
        </div>`,
      backHref: '/review/installer?menu=welcome',
      nextHref: '/review/installer?menu=ready-to-install',
      nextLabel: '&Next',
    };
  }
  if (menuId === 'ready-to-install') {
    return {
      id: menuId,
      visual: 'banner',
      heading: 'Ready to install Tech Mates Racing Overlay',
      bodyHtml: `
        <p class="installer-text">Click Install to begin the installation. Click Back to review or change any of your installation settings. Click Cancel to exit the wizard.</p>`,
      backHref: '/review/installer?menu=installer-page-02',
      nextHref: '/review/installer?menu=welcome',
      nextLabel: '&Install'
    };
  }
  return {
    id: 'welcome',
    visual: 'splash',
    heading: 'Welcome to the Tech Mates Racing Overlay Setup Wizard',
    bodyHtml: welcome.bodyHtml,
    backHref: null,
    nextHref: '/review/installer?menu=installer-page-02',
    nextLabel: '&Next',
    backDisabled: true
  };
}

function installerMaintenanceOption(label, description, disabled = false) {
  return `
    <div class="installer-maintenance-option">
      ${installerButton(label, null, { disabled, wide: true })}
      <p class="installer-text">${escapeMarkup(description)}</p>
    </div>`;
}

function installerBannerHtml(bannerUri) {
  return `
    <aside class="installer-banner">
      <img src="${bannerUri}" alt="">
    </aside>`;
}

function installerDialogBitmapHtml(dialogUri) {
  return `
    <aside class="installer-splash">
      <img src="${dialogUri}" alt="">
    </aside>`;
}

function installerCancelConfirmWindowHtml() {
  return `
    <section class="installer-window installer-cancel-window" data-menu-id="cancel-confirm" aria-label="Tech Mates Racing Overlay Setup">
      <header class="installer-titlebar">
        <span class="installer-titlebar-title">Tech Mates Racing Overlay Setup</span>
      </header>
      <main class="installer-cancel-body">
        <div class="installer-information-icon" aria-label="Information icon"></div>
        <p class="installer-text">Are you sure you want to cancel Tech Mates Racing Overlay installation?</p>
      </main>
      <footer class="installer-cancel-footer">
        ${installerButton('&Yes', '/review/installer?menu=welcome')}
        ${installerButton('&No', '/review/installer?menu=welcome')}
      </footer>
    </section>`;
}

function installerButton(label, href, { primary = false, danger = false, disabled = false, wide = false } = {}) {
  const classes = [
    'installer-button',
    primary ? 'primary' : '',
    danger ? 'danger' : '',
    disabled ? 'disabled' : '',
    wide ? 'wide' : ''
  ].filter(Boolean).join(' ');
  if (disabled || !href) {
    return `<button type="button" class="${classes}" disabled>${escapeMarkup(label)}</button>`;
  }
  return `<button type="button" class="${classes}" data-review-href="${escapeAttribute(href)}" onclick="window.location.href=this.dataset.reviewHref">${escapeMarkup(label)}</button>`;
}

function installerWelcomeContent() {
  return {
    bodyHtml: `<p class="installer-text">The Setup Wizard allows you to change the way Tech Mates Racing Overlay features are installed on your computer or to remove it from your computer. Click Next to continue or Cancel to exit the Setup Wizard.</p>`
  };
}

function assetDataUri(relativePath, mimeType) {
  return `data:${mimeType};base64,${readFileSync(resolve(repoRoot, relativePath)).toString('base64')}`;
}

function escapeMarkup(value) {
  return String(value)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function escapeAttribute(value) {
  return escapeMarkup(value);
}

function renderSettingsReviewHtml({
  previewMode = 'off',
  selectedTab = 'general',
  selectedRegion = 'general',
  reviewState = null,
  reviewComponent = null
}) {
  const settingsCss = assetText('styles/settings-general.css')
    .replace('{{THEME_CSS_VARIABLES}}', themeCssVariables())
    .replace('{{GEOMETRY_CSS_VARIABLES}}', geometryCssVariables());
  const config = settingsAppConfig({
    previewMode,
    selectedTab,
    selectedRegion,
    reviewState,
    reviewComponent
  });

  return assetText('templates/settings-general.html')
    .replace('{{SETTINGS_CSS}}', settingsCss)
    .replace('{{GEOMETRY_JSON}}', escapeHtml(overlayGeometryJson()))
    .replace('{{APP_CONFIG_JSON}}', escapeHtml(JSON.stringify(config)));
}

function escapeHtml(value) {
  return String(value)
    .replaceAll('&', '\\u0026')
    .replaceAll('<', '\\u003c')
    .replaceAll('>', '\\u003e')
    .replaceAll('\u2028', '\\u2028')
    .replaceAll('\u2029', '\\u2029');
}

export function renderOverlayHtml(name) {
  const page = browserOverlayPage(name);
  const overlayCss = assetText('styles/overlay.css')
    .replace('{{THEME_CSS_VARIABLES}}', themeCssVariables())
    .replace('{{GEOMETRY_CSS_VARIABLES}}', geometryCssVariables());
  const overlayScript = assetText('scripts/overlay-shell.js')
    .replace('{{PAGE_JSON}}', JSON.stringify(page.page))
    .replace('{{GEOMETRY_JSON}}', overlayGeometryJson())
    .replace('{{MODULE_SCRIPT}}', assetText(`modules/${page.module}.js`))
    .replace('{{PIT_WALL_PANELS}}', () => assetText('contracts/pit-wall-panels.json'))
    .replace('{{PIT_WALL_CONTRACTS}}', () => assetText('scripts/pit-wall-contracts.js'))
    .replace('{{PIT_WALL_LAYOUT}}', () => assetText('scripts/pit-wall-layout.js'))
    .replace('{{PIT_WALL_SETUP}}', () => assetText('scripts/pit-wall-setup.js'))
    .replace('{{PIT_WALL_DIAGNOSTICS}}', () => assetText('scripts/pit-wall-diagnostics.js'))
    .replace('{{PIT_WALL_COMPETITORS}}', () => assetText('scripts/pit-wall-competitors.js'));

  return assetText('templates/overlay.html')
    .replaceAll('{{TITLE}}', page.title)
    .replace('{{BODY_CLASS}}', page.bodyClass)
    .replace('{{OVERLAY_CSS}}', overlayCss)
    .replace('{{OVERLAY_SCRIPT}}', overlayScript);
}

export function overlayGeometry() {
  return JSON.parse(overlayGeometryJson());
}

function overlayGeometryJson() {
  return assetText('contracts/overlay-geometry.json');
}

function geometryCssVariables() {
  const {
    gapGraph,
    metricRows,
    streamChat,
    inputState = {},
    flags = {},
    canvasOverlays = {},
    overlaySizes = {},
    settingsGeometry = {}
  } = overlayGeometry();
  const variables = {
    '--tmr-gap-panel-padding-x': px(gapGraph.browserPanelPaddingX),
    '--tmr-gap-panel-padding-y': px(gapGraph.browserPanelPaddingY),
    '--tmr-metric-min-simple-height': px(metricRows.minimumSimpleTelemetryHeight),
    '--tmr-metric-min-simple-width': px(metricRows.minimumSimpleTelemetryWidth),
    '--tmr-metric-non-race-height-reduction': px(metricRows.nonRaceSimpleTelemetryHeightReduction),
    '--tmr-metric-pit-service-metric-only-width': px(metricRows.pitServiceMetricOnlyWidth),
    '--tmr-metric-fuel-min-height': px(metricRows.minimumFuelCalculatorHeight),
    '--tmr-metric-fuel-non-race-height': px(metricRows.fuelNonRaceHeight),
    '--tmr-metric-header-height': px(metricRows.headerChromeHeight),
    '--tmr-metric-footer-height': px(metricRows.footerChromeHeight),
    '--tmr-standings-footer-height': px(overlaySizes.standingsChromeOnlyFooterHeight),
    '--tmr-metric-body-gap': px(metricRows.bodyGap),
    '--tmr-metric-content-padding-x': px(metricRows.contentPaddingX),
    '--tmr-metric-content-padding-top': px(metricRows.contentPaddingTop),
    '--tmr-metric-content-padding-bottom': px(metricRows.contentPaddingBottom),
    '--tmr-metric-collapsed-footer-reserve-height': px(metricRows.collapsedFooterReserveHeight),
    '--tmr-metric-list-min-width': px(metricRows.metricListMinimumWidth),
    '--tmr-metric-row-plain-height': px(metricRows.plainRowHeight),
    '--tmr-metric-row-segmented-height': px(metricRows.segmentedRowHeight),
    '--tmr-metric-row-directional-height': px(metricRows.directionalRowHeight),
    '--tmr-metric-row-gap': px(metricRows.rowGap),
    '--tmr-metric-section-title-height': px(metricRows.sectionTitleHeight),
    '--tmr-metric-section-title-bottom-gap': px(metricRows.sectionTitleBottomGap),
    '--tmr-metric-section-title-inset-x': px(metricRows.sectionTitleInsetX),
    '--tmr-metric-section-gap': px(metricRows.sectionGap),
    '--tmr-metric-row-radius': px(metricRows.rowRadius),
    '--tmr-metric-row-border-width': px(metricRows.rowBorderWidth),
    '--tmr-metric-label-column-width': px(metricRows.labelColumnWidth),
    '--tmr-metric-label-padding-left': px(metricRows.labelPaddingLeft),
    '--tmr-metric-label-padding-right': px(metricRows.labelPaddingRight),
    '--tmr-metric-value-padding-left': px(metricRows.valuePaddingLeft),
    '--tmr-metric-value-padding-right': px(metricRows.valuePaddingRight),
    '--tmr-metric-value-divider-width': px(metricRows.valueDividerWidth),
    '--tmr-metric-cell-padding-y': px(metricRows.cellVerticalPadding),
    '--tmr-metric-value-segment-gap': px(metricRows.valueSegmentGap),
    '--tmr-metric-pit-service-section-gap': px(metricRows.pitServiceSectionGap),
    '--tmr-metric-grid-gap': px(metricRows.metricGridGap),
    '--tmr-metric-grid-header-height': px(metricRows.metricGridHeaderHeight),
    '--tmr-metric-grid-header-bottom-gap': px(metricRows.metricGridHeaderBottomGap),
    '--tmr-metric-grid-row-height': px(metricRows.metricGridRowHeight),
    '--tmr-metric-grid-row-gap': px(metricRows.metricGridRowGap),
    '--tmr-metric-grid-cell-inset': px(metricRows.metricGridCellInset),
    '--tmr-metric-grid-cell-gap': px(metricRows.metricGridCellGap),
    '--tmr-metric-grid-cell-min-width': px(metricRows.metricGridCellMinimumWidth),
    '--tmr-metric-grid-cell-height': px(metricRows.metricGridCellHeight),
    '--tmr-metric-fuel-v2-workbench-width': px(metricRows.fuelV2WorkbenchWidth),
    '--tmr-metric-fuel-v2-workbench-label-column-width': px(metricRows.fuelV2WorkbenchLabelColumnWidth),
    '--tmr-metric-fuel-v2-workbench-segmented-row-height': px(metricRows.fuelV2WorkbenchSegmentedRowHeight),
    '--tmr-metric-fuel-v2-workbench-value-segment-minimum-height': px(metricRows.fuelV2WorkbenchValueSegmentMinimumHeight),
    '--tmr-stream-chat-overlay-width': px(streamChat.overlayWidth),
    '--tmr-stream-chat-overlay-height': px(streamChat.overlayHeight),
    '--tmr-stream-chat-header-height': px(streamChat.headerHeight),
    '--tmr-stream-chat-header-right-reserve': px(streamChat.headerRightReserve),
    '--tmr-stream-chat-close-size': px(streamChat.closeButtonSize),
    '--tmr-stream-chat-close-right': px(streamChat.closeButtonRight),
    '--tmr-stream-chat-close-top': px(streamChat.closeButtonTop),
    '--tmr-stream-chat-content-padding-x': px(streamChat.contentHorizontalPadding),
    '--tmr-stream-chat-content-padding-top': px(streamChat.contentTopPadding),
    '--tmr-stream-chat-content-padding-bottom': px(streamChat.contentBottomPadding),
    '--tmr-stream-chat-body-max-height': px(streamChat.overlayHeight + 100),
    '--tmr-stream-chat-body-viewport-height-offset': px(streamChat.availableHeightFallbackOffset),
    '--tmr-stream-chat-row-gap': px(streamChat.rowGap),
    '--tmr-stream-chat-row-min-height': px(streamChat.rowMinHeight),
    '--tmr-stream-chat-row-padding-y': px(streamChat.rowPaddingY),
    '--tmr-stream-chat-row-padding-x': px(streamChat.rowPaddingX),
    '--tmr-stream-chat-row-radius': px(streamChat.rowRadius),
    '--tmr-stream-chat-head-gap': px(streamChat.headGap),
    '--tmr-stream-chat-head-height': px(streamChat.headHeight),
    '--tmr-stream-chat-head-text-gap': px(streamChat.headTextGap),
    '--tmr-stream-chat-badge-gap': px(streamChat.badgeGap),
    '--tmr-stream-chat-badge-max-row-fraction': String(streamChat.badgeMaxRowFraction),
    '--tmr-stream-chat-badge-max-row-width': `${Number(streamChat.badgeMaxRowFraction * 100).toFixed(3).replace(/\.?0+$/, '')}%`,
    '--tmr-stream-chat-badge-min-width': px(streamChat.badgeMinWidth),
    '--tmr-stream-chat-badge-max-width': px(streamChat.badgeMaxWidth),
    '--tmr-stream-chat-badge-height': px(streamChat.badgeHeight),
    '--tmr-stream-chat-badge-padding-x': px(streamChat.badgePaddingX),
    '--tmr-stream-chat-badge-image-size': px(streamChat.badgeImageSize),
    '--tmr-stream-chat-name-font-size': px(streamChat.nameFontSize),
    '--tmr-stream-chat-name-font-weight': String(streamChat.nameFontWeight),
    '--tmr-stream-chat-chip-gap': px(streamChat.chipGap),
    '--tmr-stream-chat-chip-max-width': px(streamChat.chipMaxWidth),
    '--tmr-stream-chat-chip-height': px(streamChat.chipHeight),
    '--tmr-stream-chat-chip-padding-x': px(streamChat.chipPaddingX),
    '--tmr-stream-chat-chip-radius': px(streamChat.chipRadius),
    '--tmr-stream-chat-chip-font-size': px(streamChat.chipFontSize),
    '--tmr-stream-chat-text-font-size': px(streamChat.textFontSize),
    '--tmr-stream-chat-text-line-height': px(streamChat.textLineHeight),
    '--tmr-stream-chat-emote-size': px(streamChat.emoteSize),
    '--tmr-stream-chat-emote-margin-top': px(streamChat.emoteMarginTop),
    '--tmr-stream-chat-emote-margin-x': px(streamChat.emoteMarginX),
    '--tmr-stream-chat-emote-margin-bottom': px(streamChat.emoteMarginBottom)
  };

  addGeometryCssVariables(variables, 'tmr-overlay-sizes', overlaySizes);
  addGeometryCssVariables(variables, 'tmr-input-state', inputState, new Set([
    'refreshIntervalMilliseconds',
    'maximumTracePoints',
    'railPreferredWidthFraction',
    'graphGridLines'
  ]));
  addGeometryCssVariables(variables, 'tmr-flags', flags, new Set([
    'refreshIntervalMilliseconds',
    'poleInsetFractionX',
    'clothAreaHeightFraction',
    'clothWidthHeightFraction',
    'clothTopFraction',
    'nativeLabelPointSize',
    'nativeCompactLabelPointSize',
    'checkeredColumns',
    'checkeredRows',
    'stripeWidthFraction',
    'cautionStripeStrideMultiplier',
    'debrisStripeStrideMultiplier',
    'meatballDiameterFraction',
    'pathControlOneFraction',
    'pathControlTwoFraction',
    'pathBottomWaveFraction',
    'gridTwoCountMaximum',
    'gridFourCountMaximum',
    'gridSixCountMaximum',
    'gridMaximumColumns'
  ]));
  addGeometryCssVariables(variables, 'tmr-canvas-overlays', canvasOverlays, new Set([
    'garageCoverAspectWidth',
    'garageCoverAspectHeight'
  ]));
  for (const [key, value] of Object.entries(settingsGeometry)) {
    variables[`--tmr-settings-${kebabCase(key)}`] = px(value);
  }

  return Object.entries(variables)
    .map(([key, value]) => `      ${key}: ${value};`)
    .join('\n');
}

function addGeometryCssVariables(variables, prefix, section, unitlessKeys = new Set()) {
  for (const [key, value] of Object.entries(section || {})) {
    if (typeof value !== 'number' || !Number.isFinite(value)) {
      continue;
    }
    variables[`--${prefix}-${kebabCase(key)}`] = unitlessKeys.has(key) ? cssNumber(value) : px(value);
  }
}

function kebabCase(value) {
  return String(value)
    .replace(/([a-z0-9])([A-Z])/g, '$1-$2')
    .replace(/[_\s]+/g, '-')
    .toLowerCase();
}

function px(value) {
  return `${cssNumber(value)}px`;
}

function cssNumber(value) {
  return Number(value).toFixed(3).replace(/\.?0+$/, '');
}

export function browserOverlayApiResponse(name, path, { live, settings = {}, model = null }) {
  const page = browserOverlayPage(name);
  if (page.modelRoute && path === page.modelRoute) {
    return { model: model ?? defaultDisplayModel(page, live, settings) };
  }
  if (path === page.settingsRoute) {
    if (page.page.id === 'track-map') {
      return {
        trackMap: settings.trackMap ?? null,
        trackMapSettings: settings.trackMapSettings ?? settings
      };
    }

    return { [page.settingsProperty]: settings };
  }
  if (path === '/api/snapshot') {
    return { live };
  }

  return null;
}

function settingsAppConfig({ previewMode = 'off', selectedTab = 'general', selectedRegion = 'general', reviewState = null, reviewComponent = null } = {}) {
  const normalizedPreviewMode = normalizePreviewMode(previewMode);
  return {
    previewMode: normalizedPreviewMode,
    selectedTab,
    selectedRegion,
    reviewComponent: normalizeReviewComponent(reviewComponent),
    unitSystem: normalizeUnitSystem(reviewState?.unitSystem || 'Metric'),
    support: {
      rawCaptureEnabled: reviewState?.support?.rawCaptureEnabled === true,
      latestBundlePath: reviewState?.support?.latestBundlePath || '',
      statusText: reviewState?.support?.statusText || '',
      statusTone: reviewState?.support?.statusTone || 'neutral',
      updateText: reviewState?.support?.updateText || 'No update available.',
      canCheckUpdates: reviewState?.support?.canCheckUpdates ?? true,
      canInstallUpdate: reviewState?.support?.canInstallUpdate ?? false,
      canRestartUpdate: reviewState?.support?.canRestartUpdate ?? false,
      updatePendingRestart: reviewState?.support?.updatePendingRestart ?? false,
      bridge: reviewState?.support?.bridge ?? unavailableOverlayBridgeReviewState()
    },
    sessionLabels: ['Practice', 'Qualifying', 'Race'],
    pitWallRoute: browserOverlayPage('pit-wall').route,
    overlays: settingsAppOverlays(reviewState, normalizedPreviewMode)
  };
}

function unavailableOverlayBridgeReviewState() {
  return {
    availability: 'Unavailable',
    enabled: false,
    pairingTransport: 'Not started — transport not implemented',
    schema: 'Not available',
    connectedPairedClients: '0 connected',
    latestFrameAge: 'No frames',
    lastSafeError: 'None reported'
  };
}

function normalizeReviewComponent(value) {
  return value === 'visibility-context' ? value : null;
}

function settingsAppOverlays(reviewState = null, previewMode = 'off') {
  const order = [
    'standings',
    'relative',
    'gap-to-leader',
    'track-map',
    'stream-chat',
    'garage-cover',
    'fuel-calculator',
    'input-state',
    'car-radar',
    'flags',
    'session-weather',
    'pit-service'
  ];
  return order.map((id) => settingsOverlayDefinition(id, reviewState, previewMode));
}

function settingsOverlayDefinition(id, reviewState = null, previewMode = 'off') {
  const page = pages[id];
  const overlayState = reviewState?.overlays?.[id] || {};
  const headerRows = settingsHeaderRows(id);
  const footerRows = settingsFooterRows(id);
  const supportsChrome = headerRows.length > 0 || footerRows.length > 0;
  const noSessionFilters = ['stream-chat', 'gap-to-leader', 'flags'].includes(id);
  const noOpacity = ['car-radar', 'flags', 'garage-cover'].includes(id);
  return {
    id,
    title: page?.title || titleCase(id.replaceAll('-', ' ')),
    subtitle: settingsOverlaySubtitle(id),
    route: page?.route || null,
    browserSize: settingsBrowserSize(id, overlayState, previewMode),
    enabled: overlayState.enabled ?? false,
    scalePercent: overlayState.scalePercent ?? 100,
    opacityPercent: overlayState.opacityPercent ?? (id === 'track-map' ? 0 : 100),
    showScale: true,
    showOpacity: !noOpacity,
    trackMapMode: overlayState.trackMapMode || 'Track',
    showSessionFilters: !noSessionFilters && id !== 'garage-cover',
    supportsChrome,
    content: overlayState.content || {},
    providerLabel: providerLabelFromState(overlayState.provider),
    provider: overlayState.provider || 'twitch',
    twitchChannel: overlayState.twitchChannel || 'techmatesracing',
    streamlabsWidgetUrl: overlayState.streamlabsWidgetUrl || '',
    garageHasImage: overlayState.garageHasImage === true,
    garagePreviewVisible: overlayState.garagePreviewVisible === true,
    classSeparatorsEnabled: contentStateValue(
      overlayState,
      'standings.class-separators.enabled',
      'Multiclass sections',
      contentStateValue(overlayState, 'standings.class-separators.enabled', 'Class separators', true)),
    showMulticlassWarning: contentStateValue(overlayState, 'radar.multiclass-warning', 'Faster-class warning', true),
    multiclassWarningSeconds: clampInteger(overlayState.multiclassWarningSeconds, 5, 3, 10),
    radarVisibilitySeconds: clampInteger(overlayState.radarVisibilitySeconds, 2, 2, 5),
    carsInClass: clampInteger(overlayState.carsInClass, 14, 1, 24),
    otherClassRows: overlayState.otherClassRows ?? 2,
    carsEachSide: overlayState.carsEachSide ?? 3,
    carsAhead: overlayState.carsAhead ?? 5,
    carsBehind: overlayState.carsBehind ?? 5,
    chrome: overlayState.chrome || {},
    headerRows,
    footerRows,
    contentTitle: settingsContentTitle(id),
    gridColumns: ['session-weather', 'pit-service', 'stream-chat'].includes(id) ? 2 : 1,
    contentRows: settingsContentRows(id, overlayState)
  };
}

export const sdkChromeOptions = {
  header: [
    ['session-type', 'Session type'], ['race-length', 'Race length'], ['laps-remaining', 'Laps remaining'],
    ['track-name', 'Track name'], ['weather', 'Weather'], ['track-temperature', 'Track temperature'],
    ['air-temperature', 'Air temperature'], ['rain', 'Rain'], ['wind', 'Wind'], ['track-usage', 'Track usage'],
    ['sim-clock', 'Sim clock'], ['local-clock', 'Local clock'], ['fuel-selected', 'Fuel selected']
  ],
  footer: [
    ['last-lap', 'Last lap'], ['best-lap', 'Best lap'], ['last-3-laps', 'Last 3 laps'],
    ['session-fastest', 'Session fastest'], ['session-best-delta', 'Live delta to session best'], ['incidents', 'Incidents'], ['fuel-selected', 'Fuel selected']
  ]
};

function supportsSdkChrome(id) {
  return ['standings', 'relative', 'fuel-calculator', 'gap-to-leader', 'session-weather', 'pit-service'].includes(id);
}

function settingsHeaderRows(id) {
  if (!supportsSdkChrome(id)) return [];
  return ['Time remaining', ...(id === 'standings' ? ['Lap progress'] : []), ...sdkChromeOptions.header.map(([, label]) => label)];
}

function settingsFooterRows(id) {
  if (!supportsSdkChrome(id)) return [];
  return [...(['standings', 'relative'].includes(id) ? ['Focus lap times'] : []), ...sdkChromeOptions.footer.map(([, label]) => label)];
}

function providerLabelFromState(provider) {
  return provider === 'streamlabs' ? 'Streamlabs' : provider === 'none' ? 'Not configured' : 'Twitch';
}

function settingsOverlaySubtitle(id) {
  return {
    standings: 'Class and overall running order for the current session.',
    relative: 'Nearby-car timing around the local in-car reference.',
    'gap-to-leader': 'Focused class gap trend and nearby leader context.',
    'fuel-calculator': 'Fuel strategy, stint targets, and source confidence.',
    'session-weather': 'Session timing, track state, and weather telemetry.',
    'pit-service': 'Pit request state, service plan, and release context.',
    'track-map': 'Live car location and sector context.',
    'stream-chat': 'Local browser-source chat setup for Streamlabs or Twitch.',
    'garage-cover': 'Local browser-source privacy cover for garage and setup scenes.',
    'input-state': 'Input rail visibility for pedal, steering, gear, and speed telemetry.',
    'car-radar': 'Local proximity radar and multiclass approach warning controls.',
    flags: 'Compact session flag strip display and size controls.'
  }[id] || 'Overlay settings and browser-source controls.';
}

export function settingsBrowserSourceSize(id, overlayState = {}, previewMode = 'off') {
  const base = browserBaseSize(id);
  let heightIncludesChromeSelection = false;
  if (id === 'input-state') {
    base[0] = inputStateBaseWidth(overlayState, base[0], previewMode);
  } else if (id === 'gap-to-leader') {
    const gapSize = gapToLeaderBaseSize(overlayState, base[0], base[1], previewMode);
    base[0] = gapSize[0];
    base[1] = gapSize[1];
  } else if (id === 'fuel-calculator') {
    base[1] = fuelCalculatorBaseHeight(overlayState, previewMode, base[1]);
  } else if (id === 'standings' || id === 'relative') {
    base[0] = tableBaseWidth(id, overlayState, base[0], previewMode);
    if (id === 'standings') {
      base[1] = standingsBaseHeight(overlayState, base[1], previewMode);
      heightIncludesChromeSelection = true;
    } else if (id === 'relative') {
      base[1] = relativeBaseHeight(overlayState, base[1]);
    }
  } else if (id === 'session-weather' || id === 'pit-service') {
    const simpleSize = simpleTelemetryBaseSize(id, overlayState, base[0], base[1], previewMode);
    base[0] = simpleSize[0];
    base[1] = simpleSize[1];
  }
  if (!heightIncludesChromeSelection) {
    base[1] = settingsChromeAdjustedBaseHeight(id, overlayState, base[1], previewMode);
  }
  const scale = Math.max(0.6, Math.min(2, Number(overlayState.scalePercent || 100) / 100));
  return {
    baseWidth: Math.round(base[0]),
    baseHeight: Math.round(base[1]),
    width: Math.round(base[0] * scale),
    height: Math.round(base[1] * scale),
    scale: Number(scale.toFixed(3)),
    scalePercent: Math.round(scale * 100)
  };
}

function browserBaseSize(id) {
  return {
    standings: [
      overlaySizeNumber('standingsBrowserReviewWidth', overlaySizeNumber('standingsWidth', 677)),
      overlaySizeNumber('standingsHeight', 313)
    ],
    relative: [overlaySizeNumber('relativeWidth', 360), overlaySizeNumber('relativeHeight', 308)],
    'gap-to-leader': [overlaySizeNumber('gapToLeaderWidth', 654), overlaySizeNumber('gapToLeaderHeight', 336)],
    'track-map': [overlaySizeNumber('trackMapWidth', 360), overlaySizeNumber('trackMapHeight', 360)],
    'stream-chat': [overlaySizeNumber('streamChatWidth', 380), overlaySizeNumber('streamChatHeight', 520)],
    'garage-cover': [overlaySizeNumber('garageCoverWidth', 1280), overlaySizeNumber('garageCoverHeight', 720)],
    'fuel-calculator': [overlaySizeNumber('fuelCalculatorWidth', 503), overlaySizeNumber('fuelCalculatorHeight', 315)],
    'input-state': [overlaySizeNumber('inputStateWidth', 520), overlaySizeNumber('inputStateHeight', 260)],
    'car-radar': [overlaySizeNumber('carRadarWidth', 300), overlaySizeNumber('carRadarHeight', 300)],
    flags: [overlaySizeNumber('flagsWidth', 270), overlaySizeNumber('flagsHeight', 128)],
    'session-weather': [overlaySizeNumber('sessionWeatherWidth', 464), overlaySizeNumber('sessionWeatherHeight', 496)],
    'pit-service': [overlaySizeNumber('pitServiceWidth', 530), overlaySizeNumber('pitServiceHeight', 707)]
  }[id] || [400, 300];
}

function standingsBaseHeight(overlayState, fullHeight, previewMode = 'off') {
  const rows = standingsRecommendedRows(overlayState, previewMode);
  return standingsHeightForRows(
    rows,
    fullHeight,
    headerChromeEnabledForSizing('standings', overlayState, previewMode),
    false);
}

function standingsRecommendedRows(overlayState, previewMode = 'off') {
  const carsInClass = clampInteger(overlayState.carsInClass, 14, 1, 24);
  const classSeparatorsEnabled = contentStateValueForSession(
    overlayState,
    'standings.class-separators.enabled',
    'Multiclass sections',
    true,
    sizingSession('standings', previewMode));
  if (!classSeparatorsEnabled) {
    return carsInClass;
  }

  const otherRows = clampInteger(overlayState.otherClassRows, 2, 0, 6);
  const classCount = otherRows > 0 ? 3 : 1;
  return Math.max(1, Math.min(24, carsInClass + classCount + Math.max(0, classCount - 1) * otherRows));
}

function standingsHeightForRows(rowCount, persistedHeight, showHeader, showFooter) {
  const rows = Math.max(1, Math.min(24, Number(rowCount || 0)));
  const persistedRows = standingsVisibleRowsForHeight(persistedHeight, showHeader, showFooter);
  if (rows <= persistedRows) return persistedHeight;

  return Math.max(
    persistedHeight,
    standingsHeaderReserveHeight(showHeader)
      + (showFooter ? 32 : 8)
      + 1
      + 30
      + rows * (30 + 5));
}

function standingsVisibleRowsForHeight(height, showHeader, showFooter) {
  const bodyHeight = Number(height || 0)
    - standingsHeaderReserveHeight(showHeader)
    - (showFooter ? 32 : 8)
    - 1;
  return Math.max(1, Math.floor((bodyHeight - 30) / (30 + 5)));
}

function standingsHeaderReserveHeight(showHeader) {
  return showHeader ? 38 + 12 : 16;
}

function overlaySizeNumber(key, fallback) {
  const value = Number(overlayGeometry().overlaySizes?.[key]);
  return Number.isFinite(value) ? value : fallback;
}

function settingsBrowserSize(id, overlayState = {}, previewMode = 'off') {
  const size = settingsBrowserSourceSize(id, overlayState, previewMode);
  return `${size.width} x ${size.height}`;
}

function fuelCalculatorBaseHeight(overlayState, previewMode, fullHeight) {
  const session = sizingSession('fuel-calculator', previewMode);
  if (session === 'practice' || session === 'qualifying') {
    const rows = [
      ['fuel-calculator.range.fuel.enabled', 'Fuel range'],
      ['fuel-calculator.usage.enabled', 'Fuel usage']
    ].filter(([key, label]) => contentStateValueForSession(overlayState, key, label, true, session)).length;
    return fuelCalculatorContentHeight(rows, rows) || 184;
  }

  const showPlan = contentStateValueForSession(overlayState, 'fuel-calculator.race.plan.enabled', 'Plan', true, session);
  const showFuel = contentStateValueForSession(overlayState, 'fuel-calculator.race.fuel.enabled', 'Fuel', true, session);
  const showStints = contentStateValueForSession(overlayState, 'fuel-calculator.race.stint-targets.enabled', 'Stint targets', true, session);
  const raceRows = (showPlan ? 1 : 0) + (showFuel ? 1 : 0);
  const stintRows = showStints ? 3 : 0;
  const sectionCount = (raceRows > 0 ? 1 : 0) + (stintRows > 0 ? 1 : 0);
  return fuelCalculatorContentHeight(raceRows + stintRows, sectionCount) || fullHeight;
}

function fuelCalculatorContentHeight(rowCount, sectionCount) {
  if (rowCount <= 0 || sectionCount <= 0) return 126;
  const rowGaps = Math.max(0, rowCount - sectionCount) * 5;
  const sectionGaps = Math.max(0, sectionCount - 1) * 8;
  const height = 38 + 26 + sectionCount * 14 + rowCount * 35 + rowGaps + sectionGaps + 8;
  return Math.max(126, Math.min(315, height));
}

function settingsChromeAdjustedBaseHeight(id, overlayState, fullHeight, previewMode = 'off') {
  const titleHeaderHeight = id === 'relative'
    ? overlaySizeNumber('relativeHeaderChromeCollapseHeight', 34)
    : 38;
  const minimumHeaderlessHeight = 80;
  if (!usesCollapsibleHeaderHeight(id) || headerChromeEnabledForSizing(id, overlayState, previewMode)) {
    return fullHeight;
  }

  return Math.max(minimumHeaderlessHeight, fullHeight - titleHeaderHeight);
}

function usesCollapsibleHeaderHeight(id) {
  return [
    'standings',
    'relative',
    'gap-to-leader',
    'fuel-calculator',
    'session-weather',
    'pit-service'
  ].includes(id);
}

function headerChromeEnabledForSizing(id, overlayState, previewMode = 'off') {
  if (!['standings', 'relative', 'fuel-calculator', 'gap-to-leader', 'session-weather', 'pit-service'].includes(id)) {
    return false;
  }

  const session = sizingSession(id, previewMode);
  return overlayState?.chrome?.header?.['Time remaining']?.[sessionKey(session)] !== false;
}

function sizingSession(id, previewMode = 'off') {
  const normalized = normalizePreviewMode(previewMode);
  if (normalized !== 'off') {
    return normalized;
  }

  return null;
}

function tableBaseWidth(id, overlayState, fullWidth, previewMode = 'off') {
  const session = sizingSession(id, previewMode);
  const widths = tableColumnWidths(id);
  const rows = settingsContentRows(id, overlayState)
    .filter((item) => contentRowRelevantForSizingSession(id, item.label, session));
  let visibleWidth = rows
    .filter((item) => contentStateValueForSession(overlayState, item.key, item.label, item.defaultEnabled !== false, session))
    .reduce((total, item) => total + (widths[item.label] || 0), 0);
  if (visibleWidth <= 0 && id !== 'relative' && widths.Driver) {
    visibleWidth = widths.Driver;
  }
  if (visibleWidth <= 0) return fullWidth;
  return visibleWidth + tableGeometryNumber('browserWidthPadding', 34);
}

function tableColumnWidths(id) {
  return {
    standings: {
      'Class position': tableGeometryNumber('standingsClassPositionWidth', 35),
      'Car number': tableGeometryNumber('standingsCarNumberWidth', 50),
      Driver: tableGeometryNumber('standingsDriverWidth', 250),
      'Class gap': tableGeometryNumber('standingsClassGapWidth', 60),
      'Previous interval': tableGeometryNumber('standingsPreviousIntervalWidth', 60),
      'Fastest lap': tableGeometryNumber('standingsFastestLapWidth', 70),
      'Last lap': tableGeometryNumber('standingsLastLapWidth', 70),
      'Pit status': tableGeometryNumber('standingsPitStatusWidth', 48),
      Penalty: tableGeometryNumber('penaltyStatusWidth', 108)
    },
    relative: {
      'Relative position': tableGeometryNumber('relativePositionWidth', 48),
      Driver: tableGeometryNumber('relativeDriverWidth', 240),
      'Relative delta': tableGeometryNumber('relativeDeltaWidth', 70),
      'Pit status': tableGeometryNumber('relativePitStatusWidth', 48),
      Penalty: tableGeometryNumber('penaltyStatusWidth', 108)
    }
  }[id] || {};
}

function tableGeometryNumber(key, fallback) {
  const value = Number(overlayGeometry().tableGeometry?.[key]);
  return Number.isFinite(value) ? value : fallback;
}

function contentRowRelevantForSizingSession(id, label, session) {
  const isNonRaceSession = session === 'practice' || session === 'qualifying';
  if (id === 'standings' && isNonRaceSession && ['Class gap', 'Previous interval'].includes(label)) {
    return false;
  }

  if (id === 'session-weather' && isNonRaceSession && ['Laps remaining', 'Laps total'].includes(label)) {
    return false;
  }

  if (id === 'pit-service' && isNonRaceSession && label === 'Session laps') {
    return false;
  }

  return true;
}

function relativeBaseHeight(overlayState, fullHeight) {
  const carsEachSide = Math.max(0, Math.min(8, Number(overlayState.carsEachSide ?? 3)));
  const rows = carsEachSide * 2 + 1;
  return Math.max(
    tableGeometryNumber('relativeMinimumHeight', 160),
    tableGeometryNumber('relativeHeightChrome', 96)
      + rows * tableGeometryNumber('relativeRowHeight', 26)
      + Math.max(0, rows - 1) * tableGeometryNumber('relativeRowGap', 5));
}

function clampInteger(value, fallback, minimum, maximum) {
  const parsed = Number.parseInt(value, 10);
  if (!Number.isFinite(parsed)) return fallback;
  return Math.max(minimum, Math.min(maximum, parsed));
}

function simpleTelemetryBaseSize(id, overlayState, fullWidth, fullHeight, previewMode = 'off') {
  const geometry = overlayGeometry().metricRows;
  const session = sizingSession(id, previewMode);
  const rows = settingsContentRows(id, overlayState)
    .filter((item) => contentRowRelevantForSizingSession(id, item.label, session));
  if (id === 'pit-service') {
    return pitServiceBaseSize(rows, overlayState, fullWidth, fullHeight, session);
  }

  const sessionFullHeight = simpleTelemetryFullHeightForSizingSession(id, fullHeight, session);
  const defaultCount = rows.filter((item) => item.defaultEnabled !== false).length;
  const enabledCount = rows.filter((item) => contentStateValueForSession(overlayState, item.key, item.label, item.defaultEnabled !== false, session)).length;
  if (enabledCount <= 0 || enabledCount >= defaultCount || defaultCount <= 1) {
    return [fullWidth, sessionFullHeight];
  }

  const progress = (enabledCount - 1) / Math.max(1, defaultCount - 1);
  const compactHeight = geometry.minimumSimpleTelemetryHeight
    + Math.round((sessionFullHeight - geometry.minimumSimpleTelemetryHeight) * progress);
  return [
    Math.min(fullWidth, geometry.minimumSimpleTelemetryWidth),
    Math.max(geometry.minimumSimpleTelemetryHeight, Math.min(sessionFullHeight, compactHeight))
  ];
}

function pitServiceBaseSize(rows, overlayState, fullWidth, fullHeight, session) {
  const geometry = overlayGeometry().metricRows;
  const enabled = new Set(rows
    .filter((item) => contentStateValueForSession(overlayState, item.key, item.label, item.defaultEnabled !== false, session))
    .map((item) => item.label));
  if (enabled.size <= 0) {
    return [fullWidth, geometry.minimumSimpleTelemetryHeight];
  }

  const sectionHeights = [];
  const sessionRows = enabled.has('Session time') || (session === 'race' && enabled.has('Session laps')) ? 1 : 0;
  addMetricSectionHeight(sectionHeights, sessionRows, sessionRows);
  const signalRows = Number(enabled.has('Release')) + Number(enabled.has('Pit status'));
  addMetricSectionHeight(sectionHeights, signalRows, signalRows);
  let serviceRows = 0;
  if (enabled.has('Fuel requested') || enabled.has('Fuel selected')) serviceRows += 1;
  if (enabled.has('Tearoff requested')) serviceRows += 1;
  if (enabled.has('Required repair') || enabled.has('Optional repair')) serviceRows += 1;
  if (enabled.has('Fast repair selected') || enabled.has('Fast repairs available')) serviceRows += 1;
  addMetricSectionHeight(sectionHeights, serviceRows, serviceRows);
  const metricHeight = sectionHeights.reduce((total, value) => total + value, 0)
    + Math.max(0, sectionHeights.length - 1) * geometry.pitServiceSectionGap;
  const tireRows = [
    'Compound',
    'Change request',
    'Set limit',
    'Sets available',
    'Sets used',
    'Pressure',
    'Temperature',
    'Wear',
    'Distance'
  ].filter((label) => enabled.has(label)).length;
  const gridHeight = tireRows <= 0
    ? 0
    : geometry.metricGridHeaderHeight
      + geometry.metricGridHeaderBottomGap
      + tireRows * geometry.metricGridRowHeight
      + Math.max(0, tireRows - 1) * geometry.metricGridRowGap;
  const contentHeight = metricHeight
    + (metricHeight > 0 && gridHeight > 0 ? geometry.metricGridGap : 0)
    + gridHeight;
  const width = tireRows > 0 ? fullWidth : Math.min(fullWidth, geometry.pitServiceMetricOnlyWidth);
  return [width, Math.max(geometry.minimumSimpleTelemetryHeight, Math.min(fullHeight, contentHeight + geometry.pitServiceContentChromeHeight))];
}

function addMetricSectionHeight(sectionHeights, rowCount, segmentedRows) {
  if (rowCount <= 0) return;
  const geometry = overlayGeometry().metricRows;
  const plainRows = Math.max(0, rowCount - segmentedRows);
  sectionHeights.push(
    geometry.sectionTitleHeight
    + geometry.sectionTitleBottomGap
    + segmentedRows * geometry.segmentedRowHeight
    + plainRows * geometry.plainRowHeight
    + Math.max(0, rowCount - 1) * geometry.rowGap
  );
}

function simpleTelemetryFullHeightForSizingSession(id, fullHeight, session) {
  if (id === 'session-weather' && (session === 'practice' || session === 'qualifying')) {
    const geometry = overlayGeometry().metricRows;
    return Math.max(geometry.minimumSimpleTelemetryHeight, fullHeight - geometry.nonRaceSimpleTelemetryHeightReduction);
  }

  return fullHeight;
}

function inputStateBaseWidth(overlayState, fullWidth, previewMode = 'off') {
  const session = sizingSession('input-state', previewMode);
  const hasGraph = contentStateValueForSession(overlayState, 'input-state.trace.throttle', 'Throttle trace', true, session)
    || contentStateValueForSession(overlayState, 'input-state.trace.brake', 'Brake trace', true, session)
    || contentStateValueForSession(overlayState, 'input-state.trace.clutch', 'Clutch trace', true, session);
  const hasRail = contentStateValueForSession(overlayState, 'input-state.current.throttle', 'Throttle %', true, session)
    || contentStateValueForSession(overlayState, 'input-state.current.brake', 'Brake %', true, session)
    || contentStateValueForSession(overlayState, 'input-state.current.clutch', 'Clutch %', true, session)
    || contentStateValueForSession(overlayState, 'input-state.current.steering', 'Steering wheel', true, session)
    || contentStateValueForSession(overlayState, 'input-state.current.gear', 'Gear', true, session)
    || contentStateValueForSession(overlayState, 'input-state.current.speed', 'Speed', true, session);
  if (hasGraph && hasRail) return fullWidth;
  if (hasGraph) return 380;
  return 276;
}

function gapToLeaderBaseSize(overlayState, fullWidth, fullHeight, previewMode = 'race') {
  const session = sizingSession('gap-to-leader', previewMode);
  const carsEnabled = Number(overlayState?.carsAhead ?? 5) > 0 || Number(overlayState?.carsBehind ?? 5) > 0;
  const hasGraph = carsEnabled && contentStateValueForSession(overlayState, 'gap.graph.enabled', 'Graph', true, session);
  const hasTrend = gapTrendRows().some(([key, label]) =>
    contentStateValueForSession(overlayState, key, label, true, session));
  if (!hasGraph && !hasTrend) {
    return [
      overlaySizeNumber('gapToLeaderMinimumWidth', 360),
      overlaySizeNumber('gapToLeaderMinimumHeight', 196)
    ];
  }
  if (!hasGraph) return [overlaySizeNumber('gapToLeaderTrendOnlyWidth', 360), fullHeight];
  if (!hasTrend) return [overlaySizeNumber('gapToLeaderGraphOnlyWidth', 444), fullHeight];
  return [fullWidth, fullHeight];
}

function gapTrendRows() {
  return [
    ['gap.trend.last.enabled', 'Last'],
    ['gap.trend.5l.enabled', '5L'],
    ['gap.trend.10l.enabled', '10L'],
    ['gap.trend.pit.enabled', 'Pit'],
    ['gap.trend.pit-lap.enabled', 'PLap'],
    ['gap.trend.stint.enabled', 'Stint'],
    ['gap.trend.tire.enabled', 'Tire'],
    ['gap.trend.status.enabled', 'Status']
  ];
}

function settingsContentTitle(id) {
  return {
    'session-weather': 'Session / Weather Cells',
    'pit-service': 'Pit Service Cells',
    'stream-chat': 'Twitch Metadata'
  }[id] || 'Content Display';
}

function settingsContentRows(id, overlayState = {}) {
  const enabled = (label, value = true, extra = {}) => {
    const key = extra.key || settingsContentOptionKey(id, label) || label;
    return {
      label,
      key,
      defaultEnabled: value,
      enabled: contentStateValue(overlayState, key, label, value),
      ...extra
    };
  };
  switch (id) {
    case 'standings':
      return [
        enabled('Class position'),
        enabled('Car number'),
        enabled('Driver'),
        enabled('Class gap'),
        enabled('Previous interval'),
        enabled('Fastest lap'),
        enabled('Last lap'),
        enabled('Pit status'),
        enabled('Penalty', false),
        enabled('Class strength of field', false)
      ];
    case 'relative':
      return [
        enabled('Relative position'),
        enabled('Driver'),
        enabled('Relative delta'),
        enabled('Pit status', false),
        enabled('Penalty', false)
      ];
    case 'gap-to-leader':
      return [
        enabled('Graph', true, { key: 'gap.graph.enabled' }),
        enabled('Last', true, { key: 'gap.trend.last.enabled' }),
        enabled('5L', true, { key: 'gap.trend.5l.enabled' }),
        enabled('10L', true, { key: 'gap.trend.10l.enabled' }),
        enabled('Pit', true, { key: 'gap.trend.pit.enabled' }),
        enabled('PLap', true, { key: 'gap.trend.pit-lap.enabled' }),
        enabled('Stint', true, { key: 'gap.trend.stint.enabled' }),
        enabled('Tire', true, { key: 'gap.trend.tire.enabled' }),
        enabled('Status', true, { key: 'gap.trend.status.enabled' })
      ];
    case 'fuel-calculator':
      return [
        enabled('Plan', true, { key: 'fuel-calculator.race.plan.enabled' }),
        enabled('Fuel', true, { key: 'fuel-calculator.race.fuel.enabled' }),
        enabled('Stint targets', true, { key: 'fuel-calculator.race.stint-targets.enabled' }),
        enabled('Fuel range', true, { key: 'fuel-calculator.range.fuel.enabled' }),
        enabled('Fuel usage', true, { key: 'fuel-calculator.usage.enabled' }),
        enabled('Model readiness', true, { key: 'fuel-calculator.model-readiness.enabled' })
      ];
    case 'track-map':
      return [
        enabled('Sector boundaries'),
        enabled('Penalty badges', false)
      ];
    case 'stream-chat':
      return [
        enabled('Author color'),
        enabled('Badges'),
        enabled('Bits'),
        enabled('First message'),
        enabled('Replies'),
        enabled('Timestamps'),
        enabled('Emotes'),
        enabled('Alerts'),
        enabled('Message IDs', false)
      ];
    case 'input-state':
      return [
        enabled('Throttle trace'),
        enabled('Brake trace'),
        enabled('Clutch trace'),
        enabled('Throttle %'),
        enabled('Brake %'),
        enabled('Clutch %'),
        enabled('Steering wheel'),
        enabled('Gear'),
        enabled('Speed')
      ];
    case 'car-radar':
      return [];
    case 'garage-cover':
      // Garage Cover's image/preview controls are general browser-source
      // controls, not a renderable content matrix. Do not surface a fake
      // toggle that cannot alter the model.
      return [];
    case 'flags':
      return [
        enabled('Green / start / ready'),
        enabled('Blue'),
        enabled('Yellow / debris / caution'),
        enabled('Red / black / repair'),
        enabled('White / checkered / final laps')
      ];
    case 'session-weather':
      return [
        enabled('Session type'),
        enabled('Session name'),
        enabled('Session mode'),
        enabled('Elapsed time'),
        enabled('Remaining time'),
        enabled('Total time'),
        enabled('Event type'),
        enabled('Car'),
        enabled('Track name'),
        enabled('Track length'),
        enabled('Laps remaining'),
        enabled('Laps total'),
        enabled('Wetness'),
        enabled('Declared surface'),
        enabled('Rubber'),
        enabled('Skies'),
        enabled('Weather'),
        enabled('Rain'),
        enabled('Wind direction'),
        enabled('Wind speed'),
        enabled('Facing wind'),
        enabled('Air temp'),
        enabled('Track temp'),
        enabled('Humidity'),
        enabled('Fog'),
        enabled('Pressure')
      ];
    case 'pit-service':
      return [
        enabled('Session time'),
        enabled('Session laps'),
        enabled('Release'),
        enabled('Pit status'),
        enabled('Fuel requested'),
        enabled('Fuel selected'),
        enabled('Tearoff requested'),
        enabled('Required repair'),
        enabled('Optional repair'),
        enabled('Fast repair selected'),
        enabled('Fast repairs available'),
        enabled('Compound'),
        enabled('Change request'),
        enabled('Set limit'),
        enabled('Sets available'),
        enabled('Sets used'),
        enabled('Pressure'),
        enabled('Temperature'),
        enabled('Wear'),
        enabled('Distance')
      ];
    default:
      return [enabled('Content')];
  }
}

function contentStateValue(overlayState, key, label, defaultValue) {
  const content = overlayState.content || {};
  if (Object.hasOwn(content, key)) return content[key] !== false;
  if (Object.hasOwn(content, label)) return content[label] !== false;
  return defaultValue;
}

function contentStateValueForSession(overlayState, key, label, defaultValue, session) {
  const content = overlayState.content || {};
  const suffix = String(session || '').trim().toLowerCase();
  if (suffix) {
    for (const candidate of [`${key}.${suffix}`, `${label}.${suffix}`]) {
      if (Object.hasOwn(content, candidate)) return content[candidate] !== false;
    }
  }

  return contentStateValue(overlayState, key, label, defaultValue);
}

function settingsContentOptionKey(id, label) {
  const maps = {
    standings: {
      'Class position': 'standings.content.standings.class-position.enabled',
      'Car number': 'standings.content.standings.car-number.enabled',
      Driver: 'standings.content.standings.driver.enabled',
      'Class gap': 'standings.content.standings.gap.enabled',
      'Previous interval': 'standings.content.standings.interval.enabled',
      'Fastest lap': 'standings.content.standings.fastest-lap.enabled',
      'Last lap': 'standings.content.standings.last-lap.enabled',
      Penalty: 'standings.content.standings.penalty.enabled',
      'Pit status': 'standings.content.standings.pit.enabled',
      'Multiclass sections': 'standings.class-separators.enabled',
      'Class separators': 'standings.class-separators.enabled',
      'Class strength of field': 'standings.class-strength-of-field.enabled'
    },
    relative: {
      'Relative position': 'relative.content.relative.position.enabled',
      Driver: 'relative.content.relative.driver.enabled',
      'Relative delta': 'relative.content.relative.gap.enabled',
      Penalty: 'relative.content.relative.penalty.enabled',
      'Pit status': 'relative.content.relative.pit.enabled'
    },
    'fuel-calculator': {
      Plan: 'fuel-calculator.race.plan.enabled',
      Fuel: 'fuel-calculator.race.fuel.enabled',
      'Stint targets': 'fuel-calculator.race.stint-targets.enabled',
      'Fuel range': 'fuel-calculator.range.fuel.enabled',
      'Fuel usage': 'fuel-calculator.usage.enabled',
      'Model readiness': 'fuel-calculator.model-readiness.enabled'
    },
    'track-map': {
      'Sector boundaries': 'track-map.sector-boundaries.enabled',
      'Penalty badges': 'track-map.penalty-badges.enabled',
      'Local map building': 'track-map.build-from-telemetry'
    },
    'input-state': {
      'Throttle trace': 'input-state.trace.throttle',
      'Brake trace': 'input-state.trace.brake',
      'Clutch trace': 'input-state.trace.clutch',
      'Throttle %': 'input-state.current.throttle',
      'Brake %': 'input-state.current.brake',
      'Clutch %': 'input-state.current.clutch',
      'Steering wheel': 'input-state.current.steering',
      Gear: 'input-state.current.gear',
      Speed: 'input-state.current.speed'
    },
    'car-radar': {
      'Faster-class warning': 'radar.multiclass-warning'
    },
    flags: {
      'Green / start / ready': 'flags.show-green',
      Blue: 'flags.show-blue',
      'Yellow / debris / caution': 'flags.show-yellow',
      'Red / black / repair': 'flags.show-critical',
      'White / checkered / final laps': 'flags.show-finish'
    },
    'stream-chat': {
      'Author color': 'stream-chat.twitch.author-color',
      Badges: 'stream-chat.twitch.badges',
      Bits: 'stream-chat.twitch.bits',
      'First message': 'stream-chat.twitch.first-message',
      Replies: 'stream-chat.twitch.replies',
      Timestamps: 'stream-chat.twitch.timestamps',
      Emotes: 'stream-chat.twitch.emotes',
      Alerts: 'stream-chat.twitch.alerts',
      'Message IDs': 'stream-chat.twitch.message-ids'
    },
    'session-weather': {
      'Session type': 'session-weather.session.type.enabled',
      'Session name': 'session-weather.session.name.enabled',
      'Session mode': 'session-weather.session.mode.enabled',
      'Elapsed time': 'session-weather.clock.elapsed.enabled',
      'Remaining time': 'session-weather.clock.remaining.enabled',
      'Total time': 'session-weather.clock.total.enabled',
      'Event type': 'session-weather.event.type.enabled',
      Car: 'session-weather.event.car.enabled',
      'Track name': 'session-weather.track.name.enabled',
      'Track length': 'session-weather.track.length.enabled',
      'Laps remaining': 'session-weather.laps.remaining.enabled',
      'Laps total': 'session-weather.laps.total.enabled',
      Wetness: 'session-weather.surface.wetness.enabled',
      'Declared surface': 'session-weather.surface.declared.enabled',
      Rubber: 'session-weather.surface.rubber.enabled',
      Skies: 'session-weather.sky.skies.enabled',
      Weather: 'session-weather.sky.weather.enabled',
      Rain: 'session-weather.sky.rain.enabled',
      'Wind direction': 'session-weather.wind.direction.enabled',
      'Wind speed': 'session-weather.wind.speed.enabled',
      'Facing wind': 'session-weather.wind.facing.enabled',
      'Air temp': 'session-weather.temps.air.enabled',
      'Track temp': 'session-weather.temps.track.enabled',
      Humidity: 'session-weather.atmosphere.humidity.enabled',
      Fog: 'session-weather.atmosphere.fog.enabled',
      Pressure: 'session-weather.atmosphere.pressure.enabled'
    },
    'pit-service': {
      'Session time': 'pit-service.session.time.enabled',
      'Session laps': 'pit-service.session.laps.enabled',
      Release: 'pit-service.signal.release.enabled',
      'Pit status': 'pit-service.signal.status.enabled',
      'Fuel requested': 'pit-service.service.fuel-requested.enabled',
      'Fuel selected': 'pit-service.service.fuel-selected.enabled',
      'Tearoff requested': 'pit-service.service.tearoff-requested.enabled',
      'Required repair': 'pit-service.service.repair-required.enabled',
      'Optional repair': 'pit-service.service.repair-optional.enabled',
      'Fast repair selected': 'pit-service.service.fast-repair-selected.enabled',
      'Fast repairs available': 'pit-service.service.fast-repair-available.enabled',
      Compound: 'pit-service.tire-analysis.compound',
      'Change request': 'pit-service.tire-analysis.change',
      'Set limit': 'pit-service.tire-analysis.set-limit',
      'Sets available': 'pit-service.tire-analysis.sets-available',
      'Sets used': 'pit-service.tire-analysis.sets-used',
      Pressure: 'pit-service.tire-analysis.pressure',
      Temperature: 'pit-service.tire-analysis.temperature',
      Wear: 'pit-service.tire-analysis.wear',
      Distance: 'pit-service.tire-analysis.distance'
    }
  };
  return maps[id]?.[label] || null;
}

export function freshLiveSnapshot(models) {
  return {
    isConnected: true,
    isCollecting: true,
    lastUpdatedAtUtc: new Date().toISOString(),
    sequence: 100,
    models
  };
}

export function assetText(relativePath) {
  return readFileSync(resolve(browserAssetRoot, relativePath), 'utf8');
}

function pageDefinition(id, title, route, options = {}) {
  return {
    title,
    route,
    aliases: (options.aliases || []).map(normalizeRoute),
    bodyClass: options.bodyClass || '',
    module: id,
    modelRoute: options.modelRoute ?? null,
    settingsRoute: options.settingsRoute ?? null,
    settingsProperty: options.settingsProperty ?? null,
    page: {
      id,
      title,
      requiresTelemetry: options.requiresTelemetry ?? true,
      renderWhenTelemetryUnavailable: options.renderWhenTelemetryUnavailable ?? false,
      fadeWhenTelemetryUnavailable: options.fadeWhenTelemetryUnavailable ?? false,
      refreshIntervalMilliseconds: options.refreshIntervalMilliseconds ?? 250,
      forwardQueryParameters: options.forwardQueryParameters ?? ['preview', 'frame', 'rel', 'spoofFocus', 'focus', 'pitService', 'trackMap', 'fixture', 'garageImageMode', 'streamChatFixture', 'sourceStart', 'sourceEnd', 'frameStart', 'frameEnd', 'replaySpeed']
    }
  };
}

function emptyDisplayModel(overlayId, title) {
  return {
    overlayId,
    title,
    status: 'waiting',
    source: 'source: waiting',
    bodyKind: 'table',
    columns: [],
    rows: [],
    metrics: [],
    points: [],
    headerItems: [],
    shouldRender: true
  };
}

function defaultDisplayModel(page, live, settings) {
  let model;
  switch (page.page.id) {
    case 'fuel-calculator':
      model = fuelCalculatorDisplayModel(page, live, settings);
      break;
    case 'car-radar':
      model = carRadarDisplayModel(page, live, settings);
      break;
    case 'track-map':
      model = trackMapDisplayModel(page, live, settings);
      break;
    case 'flags':
      model = flagsDisplayModel(page, live, settings);
      break;
    case 'pit-wall':
      model = pitWallReviewModel('waiting');
      break;
    case 'garage-cover':
      model = garageCoverDisplayModel(page, live, settings);
      break;
    case 'stream-chat':
      model = streamChatDisplayModel(page, live, settings);
      break;
    case 'input-state':
      model = inputStateDisplayModel(page, live, settings);
      break;
    default:
      model = emptyDisplayModel(page.page.id, page.title);
      break;
  }

  return withBrowserRootOpacity(model, page.page.id, settings);
}

export function pitWallReviewModel(variant = 'current', competitorCar = 10, competitorPage = 0) {
  const delayed = variant === 'delayed';
  const waiting = variant === 'waiting' || variant === 'competitors-waiting';
  const hasTiming = !delayed && !waiting;
  const status = delayed ? 'Timing delayed' : waiting ? 'Waiting for iRacing' : 'Timing current';
  const timing = hasTiming ? [
    { carIdx: 21, carNumber: '12', driverName: 'Maya Lee', carClass: 1, className: 'GTP', overallPosition: 1, classPosition: 1, classGapSeconds: 0, lastLapSeconds: 71.214, completedLaps: 26, onPitRoad: false },
    { carIdx: 5, carNumber: '88', driverName: 'Eli Ward', carClass: 2, className: 'GT3', overallPosition: 2, classPosition: 1, classGapSeconds: 0, lastLapSeconds: 79.512, completedLaps: 24, onPitRoad: true },
    { carIdx: 10, carNumber: '46', driverName: 'Noor Evans', carClass: 2, className: 'GT3', overallPosition: 3, classPosition: 2, classGapSeconds: 2.8, lastLapSeconds: 79.851, completedLaps: 24, onPitRoad: false },
    { carIdx: 32, carNumber: '93', driverName: 'Luca Romano', carClass: 2, className: 'GT3', overallPosition: 4, classPosition: 3, classGapLaps: 1, lastLapSeconds: 80.053, completedLaps: 23, onPitRoad: false }
  ] : [];
  return {
    overlayId: 'pit-wall', title: 'Pit Wall', status, source: 'iRacing session telemetry', bodyKind: 'pit-wall',
    columns: [], rows: [], metrics: [], points: [], headerItems: [], shouldRender: true, rootOpacity: 1,
    pitWall: {
      sessionKey: 'fixture-pit-wall', status, unitSystem: 'Metric', telemetryAgeSeconds: delayed ? 8 : waiting ? null : 0.2,
      session: hasTiming ? { name: 'Race', track: 'Road Atlanta', elapsedSeconds: 2120, timeRemainingSeconds: 1480, phase: 'Racing', flags: 'Green', surface: variant === 'tire-decision' ? 'Lightly wet' : 'Dry' } : null,
      teamCarIdx: hasTiming ? 10 : null,
      cameraCarIdx: hasTiming ? variant === 'spectator' ? 21 : 10 : null,
      rosterCount: timing.length,
      teamCarNumber: hasTiming ? '46' : null,
      teamDriverName: hasTiming ? 'Noor Evans' : null,
      timing,
      ...(variant === 'competitors' ? { competitorStrategy: pitWallCompetitorFixture(timing, competitorCar, competitorPage) } : {}),
      ...(variant === 'tire-decision' ? { tireCrossover: {
        status: 'Wet stop favored now', evidence: 'observed_pace', surfaceTrend: 'wetting',
        wetMinusSlickSeconds: -3.5, netSecondsSaved: 9, actionRecommended: true,
        reason: 'compared_with_staying_out'
      } } : {}),
      localCar: hasTiming && variant !== 'spectator' ? {
        carIdx: 10, fuelLiters: 42, measuredBurnLitersPerLap: 3.2, inService: false,
        requestedFuelLiters: 25, requestedTires: 4, fastRepairRequested: false
      } : null
    }
  };
}

function pitWallCompetitorFixture(timing, requestedCar, requestedPage) {
  const carIdx = timing.find(row => row.carIdx === requestedCar)?.carIdx ?? 10;
  const pages = carIdx === 10 ? 2 : 1;
  const page = Math.max(0, Math.min(pages - 1, requestedPage || 0));
  const laps = [24, 23, 22, 21].map((lap, i) => ({ kind: 'lap', lap, sessionSeconds: 2100 - i * 79.8,
    classPosition: 2, lapSeconds: 79.8 + i / 10, caution: i === 2 }));
  const visit = { kind: 'pit-visit', lap: 20, sessionSeconds: 1775, entrySeconds: 1710, laneSeconds: 65,
    stallSeconds: 36, classPosition: 2 };
  const gap = { kind: 'coverage-gap', lap: 23, sessionSeconds: 2005, classPosition: 3 };
  const field = timing.map(row => ({ carIdx: row.carIdx, current: row.carIdx !== 32,
    onPitRoad: row.carIdx === 32 ? null : row.onPitRoad, observedStintLaps: row.carIdx === 10 ? 4 : 0,
    stintSeconds: row.carIdx === 10 ? 345 : null, observedEntries: row.carIdx === 10 || row.carIdx === 5 ? 1 : 0,
    completeVisits: row.carIdx === 10 ? 1 : 0, coverageGaps: row.carIdx === 32 ? 1 : 0 }));
  return { epoch: 1, sessionSeconds: 2120, field,
    timeline: { carIdx, page, pages, observedGreenSeconds: carIdx === 10 ? 270 : 0,
      observedCautionSeconds: carIdx === 10 ? 75 : 0, pitSeenSinceSeconds: carIdx === 5 ? 2108 : null,
      events: carIdx === 10 ? page === 0 ? [...laps, visit] : [{ ...visit, kind: 'pit-exit-only', sessionSeconds: 410,
        entrySeconds: null, laneSeconds: null, stallSeconds: null, lap: 4 }] : carIdx === 32 ? [gap] : [] } };
}

function withBrowserRootOpacity(model, overlayId, settings = {}) {
  if (!model || opacityExcludedOverlayIds.has(overlayId)) {
    return model ? { ...model, rootOpacity: 1 } : model;
  }

  const percent = Number(settings?.opacityPercent ?? 100);
  const opacity = Number.isFinite(percent) ? Math.max(0.2, Math.min(1, percent / 100)) : 1;
  return { ...model, rootOpacity: opacity };
}

function flagsDisplayModel(page, live, settings) {
  const flags = Array.isArray(settings?.flags)
    ? settings.flags
    : flagItemsFromSession(live?.models?.session?.sessionFlags, live?.models?.session?.sessionState);
  const enabled = {
    green: settings?.showGreen ?? true,
    blue: settings?.showBlue ?? true,
    yellow: settings?.showYellow ?? true,
    critical: settings?.showCritical ?? true,
    finish: settings?.showFinish ?? true
  };
  const visibleFlags = flags.filter((flag) => enabled[String(flag.category || '').toLowerCase()] !== false);
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status: visibleFlags.length ? visibleFlags.map((flag) => flag.label).join(' + ').toLowerCase() : 'none',
    source: 'source: session flags telemetry',
    bodyKind: 'flags',
    headerItems: [],
    flags: {
      flags: visibleFlags,
      isWaiting: false
    },
    shouldRender: visibleFlags.length > 0
  };
}

function flagItemsFromSession(sessionFlags, sessionState) {
  const value = Number.isInteger(sessionFlags) ? sessionFlags : 0;
  const items = [];
  if ((value & 0x00000010) !== 0) items.push(flagItem('red', 'critical', 'Red', null, 'error'));
  if ((value & 0x00100000) !== 0) items.push(flagItem('meatball', 'critical', 'Repair', null, 'error'));
  if ((value & 0x00010000) !== 0) items.push(flagItem('black', 'critical', 'Black', null, 'error'));
  if ((value & 0x00008000) !== 0 || (value & 0x00004000) !== 0) items.push(flagItem('caution', 'yellow', 'Caution', (value & 0x00008000) !== 0 ? 'waving' : null, 'warning'));
  else if ((value & 0x00000040) !== 0) items.push(flagItem('debris', 'yellow', 'Debris', null, 'warning'));
  else if ((value & 0x00000008) !== 0 || (value & 0x00000100) !== 0 || (value & 0x00000200) !== 0 || (value & 0x00002000) !== 0) items.push(flagItem('yellow', 'yellow', (value & 0x00000200) !== 0 ? 'One to green' : 'Yellow', (value & 0x00000100) !== 0 || (value & 0x00002000) !== 0 ? 'waving' : null, 'warning'));
  if ((value & 0x00000020) !== 0) items.push(flagItem('blue', 'blue', 'Blue', null, 'info'));
  if ((value & 0x00000001) !== 0 || sessionState === 5) items.push(flagItem('checkered', 'finish', 'Checkered', sessionState === 5 && (value & 0x00000001) === 0 ? 'session complete' : null, 'info'));
  if ((value & 0x00000002) !== 0 || (value & 0x00001000) !== 0 || (value & 0x00000800) !== 0 || (value & 0x00000080) !== 0) items.push(flagItem('white', 'finish', (value & 0x00000002) !== 0 ? 'White' : (value & 0x00001000) !== 0 ? 'Five to go' : (value & 0x00000800) !== 0 ? 'Ten to go' : 'Crossed', null, 'info'));
  if ((value & 0x00000400) !== 0 || (value & 0x20000000) !== 0 || (value & 0x40000000) !== 0 || (value & 0x80000000) !== 0) items.push(flagItem('green', 'green', (value & 0x80000000) !== 0 ? 'Start' : (value & 0x40000000) !== 0 ? 'Set' : (value & 0x20000000) !== 0 ? 'Ready' : 'Green', (value & 0x00000400) !== 0 ? 'held' : null, 'success'));
  return items;
}

function flagItem(kind, category, label, detail, tone) {
  return { kind, category, label, detail, tone };
}

function fuelCalculatorDisplayModel(page, live, settings) {
  const unitSystem = normalizeUnitSystem(settings?.unitSystem ?? settings?.general?.unitSystem);
  const context = fuelLocalContext(live);
  if (!context.isAvailable) {
    return {
      ...emptyDisplayModel(page.page.id, page.title),
      status: context.statusText,
      source: fuelSourceFromSettings(settings, 'source: waiting'),
      bodyKind: 'metrics',
      headerItems: fuelHeaderItems(context.statusText, live, settings),
      metricSections: [],
      shouldRender: false
    };
  }

  const strategy = fuelStrategy(live, unitSystem, settings);
  const shouldRender = strategy.metricSections.length > 0;
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status: shouldRender ? strategy.status : 'hidden | no enabled content',
    source: fuelSourceFromSettings(settings, strategy.source),
    bodyKind: 'metrics',
    metrics: strategy.metricSections.flatMap((section) => section.rows),
    headerItems: fuelHeaderItems(strategy.status, live, settings),
    metricSections: strategy.metricSections,
    shouldRender
  };
}

function fuelLocalContext(live) {
  const statusText = 'waiting for local fuel context';
  if (live?.isConnected === false) {
    return { isAvailable: false, reason: 'disconnected', statusText: 'iRacing disconnected' };
  }

  if (live?.isCollecting === false) {
    return { isAvailable: false, reason: 'waiting_for_telemetry', statusText: 'waiting for telemetry' };
  }

  const reference = live?.models?.reference || {};
  const directory = live?.models?.driverDirectory || {};
  const race = live?.models?.raceEvents || {};
  const fuelPit = live?.models?.fuelPit || {};
  const playerCarIdx = validCarIdx(reference.playerCarIdx ?? directory.playerCarIdx);
  const focusCarIdx = validCarIdx(reference.focusCarIdx ?? directory.focusCarIdx);
  if (playerCarIdx == null) {
    return { isAvailable: false, reason: 'player_car_unavailable', statusText };
  }

  if (focusCarIdx == null) {
    return { isAvailable: false, reason: 'focus_unavailable', statusText };
  }

  if (focusCarIdx !== playerCarIdx || reference.focusIsPlayer === false) {
    return { isAvailable: false, reason: 'focus_on_another_car', statusText };
  }

  if (race.isInGarage === true || race.isGarageVisible === true || reference.isInGarage === true) {
    return { isAvailable: false, reason: 'garage', statusText };
  }

  if (race.isOnTrack === true || reference.isOnTrack === true) {
    return { isAvailable: true, reason: 'available', statusText: 'live' };
  }

  if (race.onPitRoad === true
    || reference.onPitRoad === true
    || reference.playerOnPitRoad === true
    || reference.playerCarInPitStall === true
    || isPitRoadTrackSurface(reference.trackSurface)
    || isPitRoadTrackSurface(reference.playerTrackSurface)
    || fuelPit.onPitRoad === true
    || fuelPit.pitstopActive === true
    || fuelPit.playerCarInPitStall === true
    || fuelPit.teamOnPitRoad === true) {
    return { isAvailable: true, reason: 'available', statusText: 'live' };
  }

  return { isAvailable: false, reason: 'not_in_car', statusText };
}

function validCarIdx(value) {
  // The normalized native model has already checked the session's dynamic
  // CarIdx schema bound. Browser review must not reapply the legacy 64 limit.
  return Number.isInteger(value) && value >= 0 ? value : null;
}

function isPitRoadTrackSurface(value) {
  return value === 1 || value === 2;
}

function fuelStrategy(live, unitSystem, settings = {}) {
  const models = live?.models || {};
  const fuelPit = models.fuelPit || {};
  const fuel = fuelPit.fuel || live?.fuel || {};
  const progress = models.raceProgress || {};
  const projection = models.raceProjection || {};
  const session = models.session || {};
  const currentFuel = positiveNumber(fuel.fuelLevelLiters ?? live?.fuel?.fuelLevelLiters);
  const fuelConfidence = fuel.confidence ?? live?.fuel?.confidence;
  const fuelPerLap = fuelConfidence === 'measured-green-lap'
    ? positiveNumber(fuel.fuelPerLapLiters ?? live?.fuel?.fuelPerLapLiters)
    : null;
  const hasTrustedBurn = fuelPerLap != null;
  const fuelPercent = positiveNumber(fuel.fuelLevelPercent ?? live?.fuel?.fuelLevelPercent);
  const maxFuel = fuelTankLiters(live, fuelPit, currentFuel, fuelPercent);
  const usageLabel = fuelUsageLabel(session);
  const sessionKey = usageLabel === 'Quali Usage' ? 'qualifying' : usageLabel === 'Practice Usage' ? 'practice' : 'race';
  const lapTime = validLapTime(fuel.lapTimeSeconds)
    ?? validLapTime(progress.strategyLapTimeSeconds)
    ?? validLapTime(projection.overallLeaderPaceSeconds)
    ?? validLapTime(progress.racePaceSeconds);
  const raceLapsRemaining = fuelRaceLapsRemaining(session, progress, projection, lapTime);
  const fuelToFinish = fuelPerLap != null && raceLapsRemaining != null ? fuelPerLap * raceLapsRemaining : null;
  const additionalFuel = fuelToFinish != null && currentFuel != null ? Math.max(0, fuelToFinish - currentFuel) : null;
  const fullTankLaps = maxFuel != null && fuelPerLap != null ? maxFuel / fuelPerLap : null;
  const hasTrustedStrategy = hasTrustedBurn && raceLapsRemaining != null && additionalFuel != null;
  const stintPlan = fuelStintPlan(currentFuel, fuelPerLap, maxFuel, raceLapsRemaining);
  const status = fuelStatus(currentFuel, fuelPerLap, raceLapsRemaining, additionalFuel, stintPlan, hasTrustedStrategy);
  const planRow = fuelMetricRow('Plan', fuelPlanText(stintPlan.plannedRaceLaps, stintPlan.plannedStintCount, stintPlan.plannedStopCount, hasTrustedStrategy), hasTrustedStrategy ? fuelStrategyTone(stintPlan) : 'waiting', [
    fuelMetricSegment('Race', formatLapCount(stintPlan.plannedRaceLaps), stintPlan.plannedRaceLaps == null ? 'waiting' : 'info'),
    fuelMetricSegment('Remain', formatFuelLaps(raceLapsRemaining), raceLapsRemaining == null ? 'waiting' : 'info'),
    fuelMetricSegment('Stints', formatTrustedCount(stintPlan.plannedStintCount, hasTrustedStrategy), hasTrustedStrategy && stintPlan.plannedStintCount != null ? stintPlan.plannedStintCount <= 1 ? 'success' : 'info' : 'waiting'),
    fuelMetricSegment('Stops', formatTrustedCount(stintPlan.plannedStopCount, hasTrustedStrategy), hasTrustedStrategy && stintPlan.plannedStopCount != null ? 'info' : 'waiting'),
    fuelMetricSegment('Save', formatFuelSaving(stintPlan.requiredFuelSavingLitersPerLap, unitSystem, hasTrustedStrategy && stintPlan.plannedStintCount != null), fuelSavingTone(stintPlan.requiredFuelSavingLitersPerLap, hasTrustedStrategy && stintPlan.plannedStintCount != null))
  ]);
  const fuelRow = fuelMetricRow('Fuel', fuelFuelText(currentFuel, fuelPerLap, additionalFuel, unitSystem, hasTrustedBurn, hasTrustedStrategy), fuelNeedTone(additionalFuel, hasTrustedStrategy), [
    fuelMetricSegment('Current', formatFuelVolume(currentFuel, unitSystem), currentFuel == null ? 'waiting' : 'info'),
    fuelMetricSegment('Burn', formatTrustedFuelPerLap(fuelPerLap, unitSystem, hasTrustedBurn), hasTrustedBurn ? 'info' : 'waiting'),
    fuelMetricSegment('Tank', formatTrustedFuelLaps(fullTankLaps, hasTrustedBurn), hasTrustedBurn && fullTankLaps != null ? 'info' : 'waiting'),
    fuelMetricSegment('Need', formatFuelNeed(additionalFuel, unitSystem, hasTrustedStrategy), fuelNeedTone(additionalFuel, hasTrustedStrategy))
  ]);
  const stintRows = hasTrustedStrategy ? stintPlan.stints
    .filter((stint) => stint.lengthLaps > 0.05 || stint.source === 'finish')
    .slice(0, 4)
    .map((stint) => fuelMetricRow(
      `Stint ${stint.number}`,
      fuelStintText(stint, unitSystem),
      fuelStintTone(stint),
      [
        fuelMetricSegment('Laps', formatStintLaps(stint), 'info'),
        fuelMetricSegment('Target', formatStintTarget(stint, unitSystem), fuelStintTargetTone(stint)),
        fuelMetricSegment('Save', formatFuelSaving(stint.requiredFuelSavingLitersPerLap, unitSystem, true), fuelSavingTone(stint.requiredFuelSavingLitersPerLap, true))
      ])) : [];
  const metricSections = [
    { title: 'Race Information', rows: [planRow, fuelRow] }
  ];
  if (usageLabel != null) {
    const nonRaceSections = [
      {
        title: 'Fuel Range',
        rows: [fuelMetricRow('Fuel', fuelNonRaceFuelText(currentFuel, fuelPerLap, fullTankLaps, unitSystem, hasTrustedBurn), currentFuel == null ? 'waiting' : 'info', [
          fuelMetricSegment('Level', formatFuelVolume(currentFuel, unitSystem), currentFuel == null ? 'waiting' : 'info'),
          fuelMetricSegment('Usage', formatTrustedFuelPerLap(fuelPerLap, unitSystem, hasTrustedBurn), hasTrustedBurn ? 'info' : 'waiting'),
          fuelMetricSegment('Range', formatTrustedFuelLaps(currentFuel != null && fuelPerLap != null ? currentFuel / fuelPerLap : null, hasTrustedBurn), currentFuel != null && hasTrustedBurn ? 'info' : 'waiting'),
          fuelMetricSegment('Tank', formatTrustedFuelLaps(fullTankLaps, hasTrustedBurn), hasTrustedBurn && fullTankLaps != null ? 'info' : 'waiting')
        ])]
      },
      { title: 'Fuel Usage', rows: [fuelUsageRow(usageLabel, fuel, unitSystem)] }
    ];
    const source = currentFuel != null
      ? `usage ${formatTrustedFuelPerLap(fuelPerLap, unitSystem, hasTrustedBurn)} (${hasTrustedBurn ? 'measured green lap' : 'unavailable'}) | range ${formatTrustedFuelLaps(currentFuel != null && fuelPerLap != null ? currentFuel / fuelPerLap : null, hasTrustedBurn)} | ${formatTrustedFuelLaps(fullTankLaps, hasTrustedBurn, ' laps/tank')} | history none`
      : 'source: waiting';
    return {
      status: currentFuel == null ? 'waiting for fuel' : hasTrustedBurn ? 'fuel range' : 'fuel level',
      metricSections: filterFuelMetricSections(nonRaceSections, settings, sessionKey),
      source
    };
  }
  if (stintRows.length > 0) {
    metricSections.push({ title: 'Stint Targets', rows: stintRows });
  }

  const source = currentFuel != null
    ? `burn ${formatTrustedFuelPerLap(fuelPerLap, unitSystem, hasTrustedBurn)} (${hasTrustedBurn ? 'measured green lap' : 'unavailable'}) | ${formatTrustedFuelLaps(fullTankLaps, hasTrustedBurn, ' laps/tank')} | history none`
    : 'source: waiting';
  return { status, metricSections: filterFuelMetricSections(metricSections, settings, sessionKey), source };
}

function filterFuelMetricSections(sections, settings, session) {
  return sections
    .map((section) => ({
      ...section,
      rows: section.rows.filter((row) => fuelMetricRowEnabled(section.title, row.label, settings, session))
    }))
    .filter((section) => section.rows.length > 0);
}

function fuelMetricRowEnabled(sectionTitle, rowLabel, settings, session) {
  if (sectionTitle === 'Stint Targets') {
    return contentStateValueForSession(settings, 'fuel-calculator.race.stint-targets.enabled', 'Stint targets', true, session);
  }

  if (sectionTitle === 'Fuel Range') {
    return contentStateValueForSession(settings, 'fuel-calculator.range.fuel.enabled', 'Fuel range', true, session);
  }

  if (sectionTitle === 'Fuel Usage') {
    return contentStateValueForSession(settings, 'fuel-calculator.usage.enabled', 'Fuel usage', true, session);
  }

  if (sectionTitle === 'Race Information' && rowLabel === 'Plan') {
    return contentStateValueForSession(settings, 'fuel-calculator.race.plan.enabled', 'Plan', true, session);
  }

  if (sectionTitle === 'Race Information' && rowLabel === 'Fuel') {
    return contentStateValueForSession(settings, 'fuel-calculator.race.fuel.enabled', 'Fuel', true, session);
  }

  return true;
}

function fuelNonRaceFuelText(currentFuel, fuelPerLap, fullTankLaps, unitSystem, hasTrustedBurn) {
  const range = currentFuel != null && fuelPerLap != null ? currentFuel / fuelPerLap : null;
  return `${formatFuelVolume(currentFuel, unitSystem)} | range ${formatTrustedFuelLaps(range, hasTrustedBurn)} | tank ${formatTrustedFuelLaps(fullTankLaps, hasTrustedBurn)}`;
}

function fuelUsageLabel(session) {
  const text = `${session?.sessionType ?? ''} ${session?.sessionName ?? ''}`.toLowerCase();
  if (text.includes('qual')) return 'Quali Usage';
  if (text.includes('practice') || text.includes('test')) return 'Practice Usage';
  return null;
}

function fuelUsageRow(label, fuel, unitSystem) {
  const samples = Number.isFinite(fuel?.measuredFuelPerLapSampleCount) ? Math.max(0, Math.trunc(fuel.measuredFuelPerLapSampleCount)) : 0;
  const average = positiveNumber(fuel?.measuredFuelPerLapAverageLiters);
  const hasMeasuredUsage = samples > 0 && average != null;
  const min = hasMeasuredUsage ? positiveNumber(fuel?.measuredFuelPerLapMinimumLiters ?? average) : null;
  const max = hasMeasuredUsage ? positiveNumber(fuel?.measuredFuelPerLapMaximumLiters ?? average) : null;
  const tone = hasMeasuredUsage ? 'info' : 'waiting';
  return fuelMetricRow(
    label,
    hasMeasuredUsage
      ? `min ${formatFuelPerLap(min, unitSystem)} | avg ${formatFuelPerLap(average, unitSystem)} | max ${formatFuelPerLap(max, unitSystem)}`
      : 'waiting for completed lap',
    tone,
    [
      fuelMetricSegment('Min', formatFuelPerLap(min, unitSystem), tone),
      fuelMetricSegment('Avg', formatFuelPerLap(average, unitSystem), tone),
      fuelMetricSegment('Max', formatFuelPerLap(max, unitSystem), tone),
      fuelMetricSegment('Laps', samples > 0 ? `${samples} ${samples === 1 ? 'lap' : 'laps'}` : '--', tone)
    ]);
}

function fuelTankLiters(live, fuelPit, currentFuel, fuelPercent) {
  const percentDerived = currentFuel != null && fuelPercent != null && fuelPercent > 0 && fuelPercent <= 1.5
    ? currentFuel / fuelPercent
    : null;
  return positiveNumber(live?.context?.car?.driverCarFuelMaxLiters)
    ?? positiveNumber(live?.context?.car?.driverCarFuelMaxLtr)
    ?? positiveNumber(percentDerived)
    ?? positiveNumber(fuelPit?.pitServiceFuelLiters)
    ?? positiveNumber(fuelPit?.pitServiceFuel);
}

function fuelRaceLapsRemaining(session, progress, projection, lapTime) {
  const direct = positiveNumber(projection.estimatedTeamLapsRemaining)
    ?? positiveNumber(projection.estimatedLapsRemaining)
    ?? positiveNumber(progress.raceLapsRemaining);
  if (direct != null) return direct;

  const lapBased = positiveNumber(session.sessionLapsRemain)
    ?? positiveNumber(session.sessionLapsRemainEx);
  if (lapBased != null && lapBased < 10000) return lapBased;

  const timeRemaining = positiveNumber(session.sessionTimeRemainSeconds);
  if (!isRacePreGreen(session) && !sessionTimeIsUnlimited(session) && timeRemaining != null && lapTime != null) {
    const leaderProgress = positiveNumber(progress.overallLeaderProgressLaps)
      ?? positiveNumber(progress.classLeaderProgressLaps);
    const carProgress = positiveNumber(progress.strategyCarProgressLaps)
      ?? positiveNumber(progress.referenceCarProgressLaps)
      ?? leaderProgress;
    if (leaderProgress != null && carProgress != null) {
      return Math.max(0, Math.ceil(leaderProgress + timeRemaining / lapTime) - carProgress);
    }

    return Math.ceil(timeRemaining / lapTime + 1);
  }

  return null;
}

function isRacePreGreen(session) {
  const state = session?.sessionState;
  if (!Number.isInteger(state) || state < 1 || state > 3) return false;
  const text = `${session?.sessionType || ''} ${session?.sessionName || ''} ${session?.eventType || ''}`.toLowerCase();
  return text.includes('race');
}

function fuelStintPlan(currentFuel, fuelPerLap, maxFuel, raceLapsRemaining) {
  const empty = {
    stints: [],
    plannedRaceLaps: null,
    plannedStintCount: null,
    plannedStopCount: null,
    requiredFuelSavingLitersPerLap: null
  };
  if (fuelPerLap == null || fuelPerLap <= 0) return empty;

  const currentStintLaps = currentFuel != null ? currentFuel / fuelPerLap : null;
  const fullTankStintLaps = maxFuel != null ? maxFuel / fuelPerLap : null;
  if (raceLapsRemaining != null && raceLapsRemaining > 0) {
    const plannedRaceLaps = Math.ceil(raceLapsRemaining);
    const plannedStintCount = plannedFuelStintCount(plannedRaceLaps, currentStintLaps, fullTankStintLaps);
    if (plannedStintCount != null && plannedStintCount > 0) {
      const targets = distributeWholeLapTargets(plannedRaceLaps, plannedStintCount);
      const stints = [];
      let displayedLapsConsumed = 0;
      const savings = [];
      for (let index = 0; index < targets.length; index++) {
        const targetLaps = targets[index];
        const availableFuel = index === 0 && currentFuel != null ? currentFuel : maxFuel;
        const requiredSaving = requiredSavingPerLap(targetLaps, fuelPerLap, availableFuel);
        if (requiredSaving != null && requiredSaving > 0) savings.push(requiredSaving);
        const remainingForDisplay = Math.max(0, raceLapsRemaining - displayedLapsConsumed);
        const lengthLaps = Math.min(targetLaps, remainingForDisplay);
        displayedLapsConsumed += targetLaps;
        stints.push({
          number: index + 1,
          lengthLaps,
          source: targets.length === 1 ? 'finish' : index === targets.length - 1 ? 'final' : 'target',
          targetLaps,
          targetFuelPerLapLiters: availableFuel != null && targetLaps > 0 ? availableFuel / targetLaps : null,
          requiredFuelSavingLitersPerLap: requiredSaving
        });
      }

      const requiredFuelSavingLitersPerLap = savings.length > 0 ? Math.max(...savings) : null;
      return {
        stints,
        plannedRaceLaps,
        plannedStintCount,
        plannedStopCount: Math.max(0, plannedStintCount - 1),
        requiredFuelSavingLitersPerLap
      };
    }
  }

  if (currentStintLaps != null) {
    return {
      ...empty,
      stints: [{
        number: 1,
        lengthLaps: raceLapsRemaining != null ? Math.min(currentStintLaps, raceLapsRemaining) : currentStintLaps,
        source: 'current fuel',
        targetLaps: null,
        targetFuelPerLapLiters: fuelPerLap,
        requiredFuelSavingLitersPerLap: null
      }]
    };
  }

  if (fullTankStintLaps != null) {
    return {
      ...empty,
      stints: [{
        number: 1,
        lengthLaps: fullTankStintLaps,
        source: 'full tank',
        targetLaps: null,
        targetFuelPerLapLiters: fuelPerLap,
        requiredFuelSavingLitersPerLap: null
      }]
    };
  }

  return empty;
}

function plannedFuelStintCount(plannedRaceLaps, currentStintLaps, fullTankStintLaps) {
  if (plannedRaceLaps <= 0) return 0;
  if (currentStintLaps != null && currentStintLaps > 0) {
    const remainingAfterCurrent = plannedRaceLaps - currentStintLaps;
    if (remainingAfterCurrent <= 0) return 1;
    return fullTankStintLaps != null && fullTankStintLaps > 0
      ? 1 + Math.ceil(remainingAfterCurrent / fullTankStintLaps)
      : 1;
  }

  return fullTankStintLaps != null && fullTankStintLaps > 0
    ? Math.ceil(plannedRaceLaps / fullTankStintLaps)
    : null;
}

function distributeWholeLapTargets(plannedRaceLaps, plannedStintCount) {
  if (plannedRaceLaps <= 0 || plannedStintCount <= 0) return [];
  const baseLaps = Math.floor(plannedRaceLaps / plannedStintCount);
  const extraLaps = plannedRaceLaps % plannedStintCount;
  return Array.from({ length: plannedStintCount }, (_, index) => baseLaps + (index < extraLaps ? 1 : 0));
}

function requiredSavingPerLap(targetLaps, fuelPerLap, availableFuel) {
  if (targetLaps <= 0 || availableFuel == null || availableFuel <= 0) return null;
  const extraFuelRequired = targetLaps * fuelPerLap - availableFuel;
  return extraFuelRequired > 0 ? extraFuelRequired / targetLaps : null;
}

function fuelStatus(currentFuel, fuelPerLap, raceLapsRemaining, additionalFuel, stintPlan, hasTrustedStrategy) {
  if (currentFuel == null && (fuelPerLap == null || raceLapsRemaining == null || stintPlan.plannedStintCount == null)) {
    return 'waiting for fuel';
  }

  if (!hasTrustedStrategy) return 'calculating strategy';

  if (stintPlan.plannedStintCount != null && stintPlan.plannedStopCount != null) {
    return stintPlan.plannedStintCount <= 1
      ? 'fuel covers finish'
      : `${stintPlan.plannedStintCount} stints / ${stintPlan.plannedStopCount} ${stintPlan.plannedStopCount === 1 ? 'stop' : 'stops'}`;
  }

  if (additionalFuel != null && additionalFuel > 0.1) {
    return `+${additionalFuel.toFixed(1)} L needed`;
  }

  return 'fuel covers finish';
}

function fuelMetricRow(label, value, tone, segments = []) {
  return { label, value, tone, segments };
}

function fuelMetricSegment(label, value, tone = 'normal') {
  return { label, value, tone };
}

function fuelPlanText(plannedRaceLaps, plannedStintCount, plannedStopCount, hasTrustedStrategy) {
  const laps = plannedRaceLaps != null ? `${plannedRaceLaps} laps` : '--';
  const stints = hasTrustedStrategy && plannedStintCount != null ? plannedStintCount <= 1 ? 'no stop' : `${plannedStintCount} stints` : 'Calculating';
  const stops = hasTrustedStrategy && plannedStopCount != null ? `${plannedStopCount} ${plannedStopCount === 1 ? 'stop' : 'stops'}` : 'Calculating';
  return `${laps} | ${stints} | ${stops}`;
}

function fuelFuelText(currentFuel, fuelPerLap, additionalFuel, unitSystem, hasTrustedBurn, hasTrustedStrategy) {
  return `${formatFuelVolume(currentFuel, unitSystem)} | ${formatTrustedFuelPerLap(fuelPerLap, unitSystem, hasTrustedBurn)} | ${formatFuelNeed(additionalFuel, unitSystem, hasTrustedStrategy)}`;
}

function fuelStintText(stint, unitSystem) {
  if (stint.source === 'finish') return 'no fuel stop needed';
  if (stint.targetLaps != null) {
    const suffix = stint.source === 'final' ? ' final' : '';
    return `${stint.targetLaps} laps${suffix} | target ${formatFuelPerLap(stint.targetFuelPerLapLiters, unitSystem)}`;
  }

  return formatFuelLaps(stint.lengthLaps);
}

function formatStintLaps(stint) {
  return stint.targetLaps != null ? `${stint.targetLaps} laps` : formatFuelLaps(stint.lengthLaps);
}

function formatStintTarget(stint, unitSystem) {
  return stint.source === 'finish'
    ? 'Finish'
    : formatFuelPerLap(stint.targetFuelPerLapLiters, unitSystem);
}

function fuelStrategyTone(stintPlan) {
  return stintPlan.requiredFuelSavingLitersPerLap != null && stintPlan.requiredFuelSavingLitersPerLap > 0.01
    ? 'warning'
    : 'info';
}

function fuelStintTone(stint) {
  return stint.requiredFuelSavingLitersPerLap != null && stint.requiredFuelSavingLitersPerLap > 0.01
    ? 'warning'
    : 'info';
}

function fuelStintTargetTone(stint) {
  if (stint.source === 'finish') return 'success';
  return stint.targetFuelPerLapLiters == null ? 'waiting' : fuelStintTone(stint);
}

function fuelSavingTone(value, known = true) {
  if (!known) return 'waiting';
  return value != null && value > 0.01 ? 'warning' : 'success';
}

function fuelNeedTone(value, known = true) {
  if (!known) return 'waiting';
  if (value == null) return 'waiting';
  return value > 0.1 ? 'warning' : 'success';
}

function formatFuelNeed(value, unitSystem, known = true) {
  if (!known) return 'Calculating';
  return value != null && value > 0.1 ? `+${formatFuelVolume(value, unitSystem)}` : 'Covered';
}

function formatFuelSaving(value, unitSystem, known = true) {
  if (!known) return 'Calculating';
  return value != null && value > 0.01 ? formatFuelPerLap(value, unitSystem) : 'None';
}

function formatTrustedCount(value, known) {
  return known ? formatCount(value) : 'Calculating';
}

function formatTrustedFuelPerLap(value, unitSystem, known) {
  return known ? formatFuelPerLap(value, unitSystem) : 'Calculating';
}

function formatTrustedFuelLaps(value, known, suffix = ' laps') {
  return known ? formatFuelLaps(value, suffix) : 'Calculating';
}

function formatLapCount(value) {
  return Number.isFinite(value) ? `${value} laps` : '--';
}

function formatFuelLaps(value, suffix = ' laps') {
  return Number.isFinite(value) ? `${value.toFixed(1)}${suffix}` : '--';
}

function formatCount(value) {
  return Number.isFinite(value) ? String(value) : '--';
}

function formatFuelVolume(liters, unitSystem) {
  const value = fuelUnitValue(liters, unitSystem);
  return value == null ? '--' : `${value.toFixed(1)} ${fuelVolumeSuffix(unitSystem)}`;
}

function formatFuelPerLap(liters, unitSystem) {
  const value = fuelUnitValue(liters, unitSystem);
  return value == null ? '--' : `${value.toFixed(1)} ${fuelPerLapSuffix(unitSystem)}`;
}

function fuelUnitValue(liters, unitSystem) {
  if (!Number.isFinite(liters)) return null;
  return unitSystem === 'Imperial' ? liters * 0.264172052 : liters;
}

function fuelVolumeSuffix(unitSystem) {
  return unitSystem === 'Imperial' ? 'gal' : 'L';
}

function fuelPerLapSuffix(unitSystem) {
  return unitSystem === 'Imperial' ? 'gal/lap' : 'L/lap';
}

function positiveNumber(value) {
  return Number.isFinite(value) && value > 0 ? value : null;
}

function validLapTime(value) {
  return Number.isFinite(value) && value > 20 && value < 1800 ? value : null;
}

function fuelHeaderItems(status, live, settings) {
  const items = [];
  if (settings?.showHeaderTimeRemaining !== false) {
    const timeRemaining = formatFuelHeaderTimeRemaining(live?.models?.session);
    if (timeRemaining) {
      items.push({ key: 'timeRemaining', value: timeRemaining, tone: fuelHeaderTone(status) });
    }
  }

  return items;
}

function fuelHeaderTone(status) {
  return 'normal';
}

function formatFuelHeaderTimeRemaining(session) {
  const seconds = session?.sessionTimeRemainSeconds;
  if (!Number.isFinite(seconds) || seconds < 0) return null;
  if (isRacePreGreen(session)) {
    if (looksLikeUnlimitedSessionTime(seconds)) return null;
  } else if (sessionTimeIsUnlimited(session)) {
    return null;
  }

  const totalSeconds = Math.ceil(seconds);
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const remainingSeconds = totalSeconds % 60;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${String(remainingSeconds).padStart(2, '0')}`;
}

function sessionTimeIsUnlimited(session) {
  return String(session?.sessionTime || '').toLowerCase().includes('unlimited')
    || looksLikeUnlimitedSessionTime(session?.sessionTimeTotalSeconds)
    || looksLikeUnlimitedSessionTime(session?.sessionTimeRemainSeconds);
}

function looksLikeUnlimitedSessionTime(seconds) {
  return Number.isFinite(seconds) && Math.abs(seconds - 604800) <= 1;
}

function fuelSourceFromSettings(settings, source) {
  return source;
}

function inputStateDisplayModel(page, live, settings) {
  const inputs = live?.models?.inputs || {};
  const unitSystem = normalizeUnitSystem(settings?.unitSystem ?? settings?.general?.unitSystem);
  const inCar = isPlayerInCar(live);
  const isAvailable = inCar && inputs.hasData === true;
  const displayInputs = isAvailable ? inputs : {};
  const brakeAbsActive = displayInputs.brakeAbsActive === true;
  const gearText = formatInputGear(displayInputs.gear);
  const rpmText = formatInputRpm(displayInputs.rpm);
  const showThrottleTrace = settings.showThrottleTrace ?? true;
  const showBrakeTrace = settings.showBrakeTrace ?? true;
  const showClutchTrace = settings.showClutchTrace ?? true;
  const showThrottle = settings.showThrottle ?? true;
  const showBrake = settings.showBrake ?? true;
  const showClutch = settings.showClutch ?? true;
  const showSteering = settings.showSteering ?? true;
  const showGear = settings.showGear ?? true;
  const showSpeed = settings.showSpeed ?? true;
  const configuredGraph = showThrottleTrace || showBrakeTrace || showClutchTrace;
  const configuredRail = showThrottle || showBrake || showClutch || showSteering || showGear || showSpeed;
  const hasGraph = isAvailable && configuredGraph;
  const hasRail = isAvailable && configuredRail;
  const hasContent = hasGraph || hasRail;
  const status = !inCar
    ? 'waiting for player in car'
    : !inputs.hasData
      ? 'waiting for car telemetry'
      : hasContent
        ? [gearText, rpmText, brakeAbsActive ? 'ABS' : null].filter(Boolean).join(' | ')
        : 'no input content enabled';
  const trace = isAvailable
    ? Array.isArray(inputs.trace)
      ? inputs.trace
      : [{
        throttle: clamp01(displayInputs.throttle),
        brake: clamp01(displayInputs.brake),
        clutch: clamp01(displayInputs.clutch),
        brakeAbsActive
      }]
    : [];
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status,
    source: '',
    headerItems: [],
    bodyKind: 'inputs',
    shouldRender: hasContent,
    inputs: {
      isAvailable,
      throttle: displayInputs.throttle,
      brake: displayInputs.brake,
      clutch: displayInputs.clutch,
      steeringWheelAngle: displayInputs.steeringWheelAngle,
      speedMetersPerSecond: displayInputs.speedMetersPerSecond,
      gear: displayInputs.gear,
      speedText: formatInputSpeed(displayInputs.speedMetersPerSecond, unitSystem),
      gearText,
      rpmText,
      steeringText: Number.isFinite(displayInputs.steeringWheelAngle)
        ? `${Math.round(displayInputs.steeringWheelAngle * 180 / Math.PI)} deg`
        : '--',
      brakeAbsActive,
      showThrottleTrace,
      showBrakeTrace,
      showClutchTrace,
      showThrottle,
      showBrake,
      showClutch,
      showSteering,
      showGear,
      showSpeed,
      hasGraph,
      hasRail,
      hasContent,
      sampleIntervalMilliseconds: 33,
      maximumTracePoints: 180,
      tracePointCount: trace.length,
      trace
    }
  };
}

function normalizeUnitSystem(value) {
  return String(value || '').trim().toLowerCase() === 'imperial'
    ? 'Imperial'
    : 'Metric';
}

function formatInputSpeed(metersPerSecond, unitSystem) {
  if (!Number.isFinite(metersPerSecond)) return '--';
  return unitSystem === 'Imperial'
    ? `${Math.round(metersPerSecond * 2.2369362921)} mph`
    : `${Math.round(metersPerSecond * 3.6)} km/h`;
}

function formatInputGear(value) {
  if (value === -1) return 'R';
  if (value === 0) return 'N';
  return Number.isFinite(value) ? String(value) : '--';
}

function formatInputRpm(value) {
  return Number.isFinite(value) ? `${Math.round(value)} rpm` : null;
}

function clamp01(value) {
  return Number.isFinite(value) ? Math.max(0, Math.min(1, value)) : 0;
}

function carRadarDisplayModel(page, live, settings = {}) {
  const spatial = live?.models?.spatial || {};
  const inCar = isPlayerInCar(live);
  const showMulticlassWarning = settings?.showMulticlassWarning ?? true;
  const multiclassWarningSeconds = clampInteger(settings?.multiclassWarningSeconds, 5, 3, 10);
  const radarVisibilitySeconds = clampInteger(settings?.radarVisibilitySeconds, 2, 2, 5);
  const strongestMulticlassApproach = carRadarMulticlassApproach(spatial, multiclassWarningSeconds);
  const renderModel = carRadarRenderModelFromState({
    isAvailable: inCar,
    hasCarLeft: spatial.hasCarLeft === true,
    hasCarRight: spatial.hasCarRight === true,
    cars: spatial.cars || [],
    strongestMulticlassApproach: showMulticlassWarning ? strongestMulticlassApproach : null,
    showMulticlassWarning,
    multiclassWarningSeconds,
    radarVisibilitySeconds,
    previewVisible: false,
    hasCurrentSignal: true,
    referenceCarClassColorHex: spatial.referenceCarClassColorHex
  });
  const hasEffectiveLeft = renderModel.cars?.some((car) => car.kind === 'side-left') === true;
  const hasEffectiveRight = renderModel.cars?.some((car) => car.kind === 'side-right') === true;
  const hasCurrentSignal = Boolean(
    hasEffectiveLeft
    || hasEffectiveRight
    || (showMulticlassWarning && strongestMulticlassApproach)
    || spatial.cars?.some((car) => isInRadarRange(car, radarVisibilitySeconds)));
  const status = !inCar
    ? 'waiting for player in car'
    : spatial.hasData === false
      ? 'waiting for radar'
      : hasEffectiveLeft && hasEffectiveRight
        ? 'cars both sides'
        : hasEffectiveLeft
        ? 'car left'
        : hasEffectiveRight
          ? 'car right'
            : showMulticlassWarning && strongestMulticlassApproach
              ? 'faster class'
              : 'clear';
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status,
    headerItems: [],
    source: inCar && spatial.hasData !== false ? 'source: spatial telemetry' : 'source: waiting',
    bodyKind: 'car-radar',
    shouldRender: renderModel.shouldRender,
    carRadar: {
      isAvailable: inCar,
      hasCarLeft: hasEffectiveLeft,
      hasCarRight: hasEffectiveRight,
      cars: spatial.cars || [],
      strongestMulticlassApproach: showMulticlassWarning ? strongestMulticlassApproach : null,
      showMulticlassWarning,
      multiclassWarningRangeSeconds: multiclassWarningSeconds,
      radarVisibilitySeconds,
      previewVisible: false,
      hasCurrentSignal,
      renderModel
    }
  };
}

function carRadarMulticlassApproach(spatial, multiclassWarningSeconds = 5) {
  const approaches = Array.isArray(spatial?.multiclassApproaches)
    ? spatial.multiclassApproaches
    : spatial?.strongestMulticlassApproach
      ? [spatial.strongestMulticlassApproach]
      : [];
  return approaches
    .filter((approach) => isInCarRadarMulticlassWarningRange(approach, multiclassWarningSeconds))
    .sort((left, right) =>
      Math.abs(left?.relativeSeconds ?? Number.POSITIVE_INFINITY)
        - Math.abs(right?.relativeSeconds ?? Number.POSITIVE_INFINITY)
      || Number(right?.urgency || 0) - Number(left?.urgency || 0))[0] || null;
}

function isInCarRadarMulticlassWarningRange(approach, multiclassWarningSeconds = 5) {
  const seconds = approach?.relativeSeconds;
  const warningSeconds = clampInteger(multiclassWarningSeconds, 5, 3, 10);
  return Number.isFinite(seconds) && seconds < -2 && seconds >= -warningSeconds;
}

export function carRadarRenderModelFromState({
  isAvailable = false,
  hasCarLeft = false,
  hasCarRight = false,
  cars = [],
  strongestMulticlassApproach = null,
  showMulticlassWarning = true,
  multiclassWarningSeconds = 5,
  radarVisibilitySeconds = 2,
  previewVisible = false,
  hasCurrentSignal = false,
  referenceCarClassColorHex = null
} = {}) {
  const empty = () => ({
    shouldRender: false,
    width: 300,
    height: 300,
    fadeInMilliseconds: 250,
    fadeOutMilliseconds: 850,
    minimumVisibleAlpha: 0.02,
    background: radarBackground(),
    rings: [],
    cars: [],
    labels: [],
    multiclassArc: null
  });

  const currentCars = uniqueRadarCars(
    (Array.isArray(cars) ? cars : []).filter((car) => isInRadarRange(car, radarVisibilitySeconds)),
    radarVisibilitySeconds);
  const sideAttachments = sideWarningAttachments(hasCarLeft, hasCarRight, currentCars, radarVisibilitySeconds);
  const effectiveHasCarLeft = hasCarLeft && Boolean(sideAttachments.left);
  const effectiveHasCarRight = hasCarRight && Boolean(sideAttachments.right);
  const multiclassArc = showMulticlassWarning && strongestMulticlassApproach
    && isInCarRadarMulticlassWarningRange(strongestMulticlassApproach, multiclassWarningSeconds)
    ? multiclassApproachArc(strongestMulticlassApproach)
    : null;
  const hasRenderableSignal = currentCars.length > 0
    || effectiveHasCarLeft
    || effectiveHasCarRight
    || Boolean(multiclassArc);
  const shouldRender = previewVisible || (isAvailable && hasRenderableSignal);
  if (!shouldRender) return empty();

  const renderCars = [
    ...radarCarPlacements(currentCars, sideAttachments, radarVisibilitySeconds).map((placement) => nearbyCarRectangle(placement, radarVisibilitySeconds)),
    ...sideWarningRectangles(effectiveHasCarLeft, effectiveHasCarRight, sideAttachments, radarVisibilitySeconds),
    playerCarRectangle(referenceCarClassColorHex)
  ];
  const rings = [distanceRing(1), distanceRing(2)];
  const labels = rings.map((ring) => ring.label).filter(Boolean);
  if (multiclassArc?.label) labels.push(multiclassArc.label);

  return {
    shouldRender: true,
    width: 300,
    height: 300,
    fadeInMilliseconds: 250,
    fadeOutMilliseconds: 850,
    minimumVisibleAlpha: 0.02,
    background: radarBackground(),
    rings,
    cars: renderCars,
    labels,
    multiclassArc
  };
}

const radarConstants = {
  radarInset: 4,
  radarDiameter: 292,
  radarCenter: 150,
  focusedCarLengthMeters: 4.746,
  contactWindowMeters: 4.746,
  proximityWarningGapMeters: 2,
  proximityRedStart: 0.74,
  timingAwareVisibilitySeconds: 2,
  maximumTimingAwareRangeMultiplier: 15,
  timingAwareEdgeOpacity: 0.2,
  maxWideRowRadarCars: 18,
  focusedCarWidth: 20,
  focusedCarHeight: 36,
  radarCarWidth: 20,
  radarCarHeight: 36,
  carCornerRadius: 4,
  separatedCarPaddingPixels: 2,
  radarEdgeCenterPaddingPixels: 2,
  gridRowReferenceMeters: 8,
  minimumDistinctRowGapPixels: 48,
  wideRowBucketPixels: 30,
  wideRowLongitudinalBucketMeters: 2,
  wideRowSlotPitchPixels: 36,
  multiclassWarningArcStartDegrees: 62.5,
  multiclassWarningArcSweepDegrees: 55
};
radarConstants.radarRadius = radarConstants.radarDiameter / 2;
radarConstants.radarRangeMeters = radarConstants.focusedCarLengthMeters * 6;
radarConstants.maximumTimingAwareRangeMeters = radarConstants.focusedCarLengthMeters * radarConstants.maximumTimingAwareRangeMultiplier;
radarConstants.sideAttachmentWindowMeters = radarConstants.focusedCarLengthMeters * 2;
radarConstants.usableRadarRadius = radarConstants.radarRadius - radarConstants.radarEdgeCenterPaddingPixels;
radarConstants.distinctRowPixelsPerMeter = radarConstants.minimumDistinctRowGapPixels / radarConstants.gridRowReferenceMeters;

function radarBackground() {
  return {
    x: radarConstants.radarInset,
    y: radarConstants.radarInset,
    width: radarConstants.radarDiameter,
    height: radarConstants.radarDiameter,
    fill: rgba(12, 18, 22, 82),
    stroke: rgba(0, 232, 255, 88),
    strokeWidth: 1.2,
    label: null
  };
}

function distanceRing(index) {
  const inset = radarConstants.radarDiameter * index / 6;
  const radius = radarConstants.radarDiameter / 2 - inset;
  return {
    x: radarConstants.radarInset + inset,
    y: radarConstants.radarInset + inset,
    width: radarConstants.radarDiameter - inset * 2,
    height: radarConstants.radarDiameter - inset * 2,
    fill: null,
    stroke: rgba(255, 255, 255, 40),
    strokeWidth: 1,
    label: {
      text: formatRingDistance(radius),
      x: radarConstants.radarCenter + radius * 0.35,
      y: radarConstants.radarCenter - radius - 8,
      width: 58,
      height: 16,
      fontSize: 7.5,
      bold: false,
      alignment: 'near',
      color: rgba(220, 230, 236, 118)
    }
  };
}

function formatRingDistance(offsetPixels) {
  return `${Math.round(distanceForLongitudinalOffset(offsetPixels))}m`;
}

function distanceForLongitudinalOffset(offsetPixels) {
  const separatedCenterOffset = Math.min(
    radarConstants.usableRadarRadius,
    radarConstants.focusedCarHeight / 2 + radarConstants.radarCarHeight / 2 + radarConstants.separatedCarPaddingPixels);
  const absOffset = Math.max(0, Math.min(radarConstants.usableRadarRadius, Math.abs(offsetPixels)));
  if (absOffset <= separatedCenterOffset) {
    return radarConstants.contactWindowMeters * absOffset / Math.max(0.001, separatedCenterOffset);
  }

  return radarConstants.contactWindowMeters
    + (absOffset - separatedCenterOffset) / radarConstants.distinctRowPixelsPerMeter;
}

function uniqueRadarCars(cars, radarVisibilitySeconds = 2) {
  const byCar = new Map();
  for (const car of cars) {
    const current = byCar.get(car.carIdx);
    if (!current || Math.abs(rangeRatio(car, radarVisibilitySeconds)) < Math.abs(rangeRatio(current, radarVisibilitySeconds))) {
      byCar.set(car.carIdx, car);
    }
  }
  return [...byCar.values()];
}

function sideWarningAttachments(hasCarLeft, hasCarRight, cars, radarVisibilitySeconds = 2) {
  const used = new Set();
  const left = hasCarLeft ? selectSideAttachment(cars, used, radarVisibilitySeconds) : null;
  if (left) used.add(left.carIdx);
  const right = hasCarRight ? selectSideAttachment(cars, used, radarVisibilitySeconds) : null;
  return { left, right };
}

function selectSideAttachment(cars, used, radarVisibilitySeconds = 2) {
  return cars
    .filter((car) => !used.has(car.carIdx) && isSideAttachmentCandidate(car, radarVisibilitySeconds))
    .sort((a, b) => Math.abs(rangeRatio(a, radarVisibilitySeconds)) - Math.abs(rangeRatio(b, radarVisibilitySeconds)) || a.carIdx - b.carIdx)[0] || null;
}

function isSideAttachmentCandidate(car, radarVisibilitySeconds = 2) {
  return isInRadarRange(car, radarVisibilitySeconds)
    && Number.isFinite(car.relativeMeters)
    && Math.abs(car.relativeMeters) <= radarConstants.sideAttachmentWindowMeters;
}

function radarCarPlacements(cars, sideAttachments, radarVisibilitySeconds = 2) {
  const usableRadius = radarConstants.usableRadarRadius;
  const visibleCars = cars
    .filter((car) => car.carIdx !== sideAttachments.left?.carIdx && car.carIdx !== sideAttachments.right?.carIdx)
    .sort((a, b) => Math.abs(rangeRatio(a, radarVisibilitySeconds)) - Math.abs(rangeRatio(b, radarVisibilitySeconds)))
    .slice(0, radarConstants.maxWideRowRadarCars);
  const candidates = visibleCars.map((car, index) => {
    const offset = longitudinalOffset(car, usableRadius, radarVisibilitySeconds);
    return {
      car,
      sourceIndex: index,
      idealOffset: offset,
      longitudinalMeters: Number.isFinite(car.relativeMeters) ? car.relativeMeters : null,
      direction: placementDirection(car, index, offset)
    };
  });
  const rows = [];
  for (const candidate of candidates.sort((a, b) => a.idealOffset - b.idealOffset)) {
    const row = rows.find((entry) => isSameWideRadarRow(entry, candidate));
    if (row) {
      row.candidates.push(candidate);
    } else {
      rows.push({
        anchorOffset: candidate.idealOffset,
        anchorMeters: candidate.longitudinalMeters,
        direction: candidate.direction,
        candidates: [candidate]
      });
    }
  }
  return rows.flatMap((row) => placementsForRow(row, usableRadius));
}

function isSameWideRadarRow(row, candidate) {
  if (Math.abs(row.direction - candidate.direction) > 0.001) return false;
  if (Number.isFinite(row.anchorMeters) && Number.isFinite(candidate.longitudinalMeters)) {
    return Math.abs(row.anchorMeters - candidate.longitudinalMeters) <= radarConstants.wideRowLongitudinalBucketMeters;
  }
  return Math.abs(row.anchorOffset - candidate.idealOffset) <= radarConstants.wideRowBucketPixels;
}

function placementsForRow(row, usableRadius) {
  if (!row.candidates.length) return [];
  const rowOffset = row.candidates.reduce((sum, candidate) => sum + candidate.idealOffset, 0) / row.candidates.length;
  const clampedRowMagnitude = Math.min(Math.abs(rowOffset), usableRadius);
  const availableHalfWidth = Math.sqrt(Math.max(0, usableRadius * usableRadius - clampedRowMagnitude * clampedRowMagnitude));
  const maxCenterOffset = Math.max(0, availableHalfWidth - radarConstants.radarCarWidth / 2 - 4);
  const minimumSlots = row.candidates.length > 1 ? 2 : 1;
  const maxSlots = Math.max(minimumSlots, Math.floor(maxCenterOffset * 2 / radarConstants.wideRowSlotPitchPixels) + 1);
  const visibleCandidates = row.candidates
    .sort((a, b) => a.sourceIndex - b.sourceIndex || a.car.carIdx - b.car.carIdx)
    .slice(0, maxSlots);
  const xOffsets = focusOverlappingRow(rowOffset)
    ? focusAvoidingXOffsets(visibleCandidates.length, maxCenterOffset)
    : centeredXOffsets(visibleCandidates.length);
  return visibleCandidates.slice(0, xOffsets.length).map((candidate, slotIndex) => {
    return {
      car: candidate.car,
      x: radarConstants.radarCenter + xOffsets[slotIndex] - radarConstants.radarCarWidth / 2,
      y: radarConstants.radarCenter - rowOffset - radarConstants.radarCarHeight / 2,
      offset: rowOffset
    };
  });
}

function centeredXOffsets(count) {
  const lineWidth = radarConstants.wideRowSlotPitchPixels * Math.max(0, count - 1);
  return Array.from({ length: count }, (_, index) => index * radarConstants.wideRowSlotPitchPixels - lineWidth / 2);
}

function focusOverlappingRow(rowOffset) {
  const verticalSeparation = radarConstants.focusedCarHeight / 2 + radarConstants.radarCarHeight / 2 + 4;
  return Math.abs(rowOffset) < verticalSeparation;
}

function focusAvoidingXOffsets(count, maxCenterOffset) {
  const minimumOffset = radarConstants.focusedCarWidth / 2 + radarConstants.radarCarWidth / 2 + 22;
  if (maxCenterOffset < minimumOffset) {
    return centeredXOffsets(count);
  }

  const offsets = [];
  const signs = count === 1 ? [1] : [-1, 1];
  for (let lane = 0; offsets.length < count; lane += 1) {
    for (const sign of signs) {
      const offset = sign * (minimumOffset + lane * radarConstants.wideRowSlotPitchPixels);
      if (Math.abs(offset) <= maxCenterOffset) {
        offsets.push(offset);
      }
      if (offsets.length >= count) break;
    }
    if (minimumOffset + lane * radarConstants.wideRowSlotPitchPixels > maxCenterOffset + radarConstants.wideRowSlotPitchPixels) break;
  }
  return offsets.length ? offsets : centeredXOffsets(count);
}

function nearbyCarRectangle(placement, radarVisibilitySeconds = 2) {
  const visualAlpha = radarEntryOpacity(placement.car, radarVisibilitySeconds);
  return {
    kind: 'nearby',
    carIdx: placement.car.carIdx,
    x: placement.x,
    y: placement.y,
    width: radarConstants.radarCarWidth,
    height: radarConstants.radarCarHeight,
    radius: radarConstants.carCornerRadius,
    fill: proximityColor(proximityTint(placement.car), visualAlpha),
    stroke: classBorderColor(placement.car.carClassColorHex, visualAlpha),
    strokeWidth: 2
  };
}

function sideWarningRectangles(hasCarLeft, hasCarRight, sideAttachments, radarVisibilitySeconds = 2) {
  const rectangles = [];
  const usableRadius = radarConstants.usableRadarRadius;
  if (hasCarLeft) {
    rectangles.push(sideWarningRectangle('left', radarConstants.radarCenter - 42, sideWarningCenterY(usableRadius, sideAttachments.left, radarVisibilitySeconds), sideAttachments.left));
  }
  if (hasCarRight) {
    rectangles.push(sideWarningRectangle('right', radarConstants.radarCenter + 42, sideWarningCenterY(usableRadius, sideAttachments.right, radarVisibilitySeconds), sideAttachments.right));
  }
  return rectangles;
}

function sideWarningRectangle(side, centerX, centerY, attachment) {
  const fillAlpha = attachment ? 245 : 238;
  return {
    kind: `side-${side}`,
    carIdx: attachment?.carIdx ?? null,
    x: centerX - radarConstants.radarCarWidth / 2,
    y: centerY - radarConstants.radarCarHeight / 2,
    width: radarConstants.radarCarWidth,
    height: radarConstants.radarCarHeight,
    radius: radarConstants.carCornerRadius,
    fill: rgba(236, 112, 99, fillAlpha),
    stroke: classBorderColor(attachment?.carClassColorHex, fillAlpha / 255),
    strokeWidth: 2
  };
}

function sideWarningCenterY(usableRadius, car, radarVisibilitySeconds = 2) {
  if (!car) return radarConstants.radarCenter;
  const maximumBias = radarConstants.focusedCarHeight * 0.55;
  const offset = Math.max(-maximumBias, Math.min(maximumBias, longitudinalOffset(car, usableRadius, radarVisibilitySeconds)));
  return radarConstants.radarCenter - offset;
}

function playerCarRectangle(referenceCarClassColorHex) {
  return {
    kind: 'focus',
    carIdx: null,
    x: radarConstants.radarCenter - radarConstants.focusedCarWidth / 2,
    y: radarConstants.radarCenter - radarConstants.focusedCarHeight / 2,
    width: radarConstants.focusedCarWidth,
    height: radarConstants.focusedCarHeight,
    radius: radarConstants.carCornerRadius,
    fill: rgba(255, 255, 255, 240),
    stroke: classBorderColor(referenceCarClassColorHex, 1),
    strokeWidth: 2
  };
}

function multiclassApproachArc(approach) {
  const urgency = Math.max(0, Math.min(1, Number.isFinite(approach.urgency) ? approach.urgency : 0));
  const alpha = Math.round(120 + urgency * 110);
  return {
    x: radarConstants.radarInset + 4,
    y: radarConstants.radarInset + 4,
    width: radarConstants.radarDiameter - 8,
    height: radarConstants.radarDiameter - 8,
    startDegrees: radarConstants.multiclassWarningArcStartDegrees,
    sweepDegrees: radarConstants.multiclassWarningArcSweepDegrees,
    strokeWidth: 5,
    stroke: rgba(236, 112, 99, alpha),
    label: {
      text: Number.isFinite(approach.relativeSeconds)
        ? `Faster class approaching ${Math.abs(approach.relativeSeconds).toFixed(1)}s`
        : 'Faster class approaching',
      x: radarConstants.radarInset + 28,
      y: radarConstants.radarInset + radarConstants.radarDiameter - 48,
      width: radarConstants.radarDiameter - 56,
      height: 18,
      fontSize: 9,
      bold: true,
      alignment: 'center',
      color: rgba(255, 225, 220, alpha)
    }
  };
}

function longitudinalOffset(car, usableRadius, radarVisibilitySeconds = 2) {
  if (Number.isFinite(car.relativeMeters)) {
    return longitudinalOffsetFromDistance(placementMeters(car.relativeMeters), usableRadius);
  }
  return Math.sign(car.relativeLaps || 0) * usableRadius;
}

function longitudinalOffsetFromDistance(meters, usableRadius) {
  const sign = Math.sign(meters);
  if (sign === 0) return 0;
  const absMeters = Math.abs(meters);
  const separatedCenterOffset = Math.min(
    usableRadius,
    radarConstants.focusedCarHeight / 2 + radarConstants.radarCarHeight / 2 + radarConstants.separatedCarPaddingPixels);
  if (absMeters <= radarConstants.contactWindowMeters) {
    return sign * (absMeters / radarConstants.contactWindowMeters) * separatedCenterOffset;
  }
  const rowAwareOffset = separatedCenterOffset
    + (absMeters - radarConstants.contactWindowMeters) * radarConstants.distinctRowPixelsPerMeter;
  return sign * rowAwareOffset;
}

function placementDirection(car, index, idealOffset) {
  if (idealOffset < 0) return -1;
  if (idealOffset > 0) return 1;
  if (Math.abs(car.relativeLaps || 0) > 0.0001) return car.relativeLaps < 0 ? -1 : 1;
  return index % 2 === 0 ? 1 : -1;
}

function rangeRatio(car, radarVisibilitySeconds = 2) {
  if (Number.isFinite(car.relativeMeters)) {
    return Math.max(-1, Math.min(1, car.relativeMeters / visualRadarRangeMeters(car, radarVisibilitySeconds)));
  }
  return Math.sign(car.relativeLaps || 0);
}

function isInRadarRange(car, radarVisibilitySeconds = 2) {
  return Number.isFinite(car?.relativeMeters) && Math.abs(car.relativeMeters) <= visualRadarRangeMeters(car, radarVisibilitySeconds);
}

function proximityColor(proximityTintValue, visualAlpha) {
  const normalized = Math.max(0, Math.min(1, proximityTintValue));
  const alpha = scaleAlpha(238, visualAlpha);
  if (normalized <= 0) return rgba(255, 255, 255, alpha);
  if (normalized < radarConstants.proximityRedStart) {
    const yellowMix = smoothStep(0, radarConstants.proximityRedStart, normalized);
    return rgba(lerp(255, 255, yellowMix), lerp(255, 220, yellowMix), lerp(255, 66, yellowMix), alpha);
  }
  const redMix = smoothStep(radarConstants.proximityRedStart, 1, normalized);
  return rgba(lerp(255, 255, redMix), lerp(220, 24, redMix), lerp(66, 16, redMix), alpha);
}

function proximityTint(car) {
  return Number.isFinite(car.relativeMeters) ? bumperGapProximity(Math.abs(car.relativeMeters)) : 0;
}

function radarEntryOpacity(car, radarVisibilitySeconds = 2) {
  if (!Number.isFinite(car.relativeMeters)) return 0;
  const physicalOpacity = opacityBetweenRangeEdgeAndWarningStart(
    Math.abs(car.relativeMeters),
    radarConstants.contactWindowMeters + radarConstants.proximityWarningGapMeters,
    radarConstants.radarRangeMeters);
  const timingAwareOpacity = timingAwareEntryOpacity(
    Math.abs(car.relativeMeters),
    visualRadarRangeMeters(car, radarVisibilitySeconds));
  return Math.max(physicalOpacity, timingAwareOpacity);
}

function timingAwareEntryOpacity(absoluteMeters, visualRangeMeters) {
  if (visualRangeMeters <= radarConstants.radarRangeMeters || absoluteMeters >= visualRangeMeters) return 0;
  if (absoluteMeters <= radarConstants.radarRangeMeters) return radarConstants.timingAwareEdgeOpacity;
  const normalized = 1 - Math.max(
    0,
    Math.min(1, (absoluteMeters - radarConstants.radarRangeMeters) / Math.max(0.001, visualRangeMeters - radarConstants.radarRangeMeters)));
  return radarConstants.timingAwareEdgeOpacity * smoothStep(0, 1, normalized);
}

function placementMeters(meters) {
  return Math.sign(meters) * Math.min(Math.abs(meters), radarConstants.radarRangeMeters);
}

function visualRadarRangeMeters(car, radarVisibilitySeconds = 2) {
  const range = radarConstants.radarRangeMeters;
  if (!Number.isFinite(car?.relativeMeters) || !Number.isFinite(car?.relativeSeconds)) return range;
  const absMeters = Math.abs(car.relativeMeters);
  const absSeconds = Math.abs(car.relativeSeconds);
  if (absMeters <= range || absSeconds <= 0.05) return range;
  const inferredMetersPerSecond = absMeters / absSeconds;
  if (!Number.isFinite(inferredMetersPerSecond) || inferredMetersPerSecond <= 0) return range;
  const timingAwareRange = inferredMetersPerSecond * clampInteger(radarVisibilitySeconds, 2, 2, 5);
  return Math.max(
    range,
    Math.min(radarConstants.maximumTimingAwareRangeMeters, timingAwareRange));
}

function opacityBetweenRangeEdgeAndWarningStart(absoluteValue, warningStart, radarRange) {
  if (absoluteValue <= warningStart) return 1;
  if (radarRange <= warningStart) return absoluteValue <= radarRange ? 1 : 0;
  const normalized = 1 - Math.max(0, Math.min(1, (absoluteValue - warningStart) / (radarRange - warningStart)));
  return smoothStep(0, 1, normalized);
}

function bumperGapProximity(centerDistanceMeters) {
  return 1 - Math.max(0, Math.min(1, (centerDistanceMeters - radarConstants.focusedCarLengthMeters) / radarConstants.proximityWarningGapMeters));
}

function scaleAlpha(alpha, multiplier) {
  return Math.round(Math.max(0, Math.min(255, alpha * multiplier)));
}

function classBorderColor(colorHex, visualAlpha) {
  const parsed = parseHexColor(colorHex);
  const alpha = scaleAlpha(245, visualAlpha);
  return parsed
    ? rgba(parsed.red, parsed.green, parsed.blue, alpha)
    : rgba(255, 255, 255, alpha);
}

function parseHexColor(value) {
  if (typeof value !== 'string') return null;
  const token = value.trim().replace(/^#/, '');
  if (!/^[0-9a-fA-F]{6}$/.test(token)) return null;
  return {
    red: Number.parseInt(token.slice(0, 2), 16),
    green: Number.parseInt(token.slice(2, 4), 16),
    blue: Number.parseInt(token.slice(4, 6), 16)
  };
}

function smoothStep(edge0, edge1, value) {
  const ratio = Math.max(0, Math.min(1, (value - edge0) / (edge1 - edge0)));
  return ratio * ratio * (3 - 2 * ratio);
}

function lerp(start, end, ratio) {
  return Math.round(start + (end - start) * ratio);
}

function rgba(red, green, blue, alpha) {
  return { red, green, blue, alpha };
}

function trackMapDisplayModel(page, live, settings) {
  const mode = String(settings?.trackMapSettings?.mode || '').toLowerCase();
  if (mode === 'rings' || mode === 'rows') {
    return alternateTrackMapDisplayModel(page, live, settings, mode);
  }

  const includeUserMaps = settings?.trackMapSettings?.includeUserMaps ?? settings?.includeUserMaps ?? true;
  const hasGeneratedTrackMap = hasGeneratedTrackMapAsset(settings?.trackMap);
  const renderModel = trackMapPenaltyFixture(trackMapRenderModel(live, settings), settings);
  const markers = trackMapMarkers(live);
  const telemetryAvailable = telemetryIsAvailable(live);
  if (telemetryAvailable && settings?.trackMapSettings?.showFixturePitRejoin) {
    renderModel.pitRejoin = trackMapPitRejoinFixture;
  }
  const hasMarkers = renderModel.markers.length > 0;
  const shouldRender = telemetryAvailable && renderModel.primitives.length > 0;
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status: telemetryAvailable
      ? hasGeneratedTrackMap
        ? hasMarkers ? 'live' : 'live | no active markers'
        : hasMarkers ? 'track map | circle fallback' : 'track map | circle fallback | no active markers'
      : 'waiting for telemetry',
    headerItems: [],
    source: telemetryAvailable
      ? hasGeneratedTrackMap
        ? `source: IBT-derived Nurburgring 24h track map | live position telemetry${hasMarkers ? '' : ' | no active markers'}`
        : `source: live position telemetry | map fallback: no generated track map${hasMarkers ? '' : ' | no active markers'}`
      : 'source: waiting',
    bodyKind: 'track-map',
    shouldRender,
    trackMap: {
      markers,
      sectors: live?.models?.trackMap?.sectors || [],
      showSectorBoundaries: settings?.trackMapSettings?.showSectorBoundaries ?? settings?.showSectorBoundaries ?? true,
      internalOpacity: settings?.trackMapSettings?.internalOpacity ?? settings?.internalOpacity ?? 0,
      includeUserMaps,
      renderModel
    }
  };
}

function alternateTrackMapDisplayModel(page, live, settings, mode) {
  // Browser review displays synthetic model data. The drawing payload in this fixture
  // comes from the same C# TrackMapRenderModel used by Windows and localhost/OBS.
  const fixture = trackMapLapGroupFixture.cases[settings.trackMapSettings.lapGroupsFixture || 'populated'];
  const available = telemetryIsAvailable(live);
  const renderModel = trackMapPenaltyFixture(fixture.renderModels[mode], settings);
  const map = available
    ? { lapGroups: fixture.lapGroups, renderModel }
    : { renderModel: { ...renderModel, isAvailable: false, primitives: [], markers: [], labels: [] } };
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status: !available ? 'waiting for telemetry' : fixture.lapGroups.state === 'ready' ? 'live' : 'waiting for lap groups',
    source: available ? 'source: synthetic lap-group fixture' : 'source: waiting',
    bodyKind: 'track-map',
    shouldRender: available,
    trackMap: map
  };
}

function trackMapPenaltyFixture(renderModel, settings) {
  if (!settings?.trackMapSettings?.showFixturePenalty) return renderModel;

  const penalty = carRaceControlPenaltyFixture;
  const geometry = overlayGeometry().canvasOverlays;
  return {
    ...renderModel,
    markers: renderModel.markers.map(marker => marker.carIdx !== penalty.carIdx ? marker : {
      ...marker,
      penaltyBadge: {
        penalty,
        bounds: {
          x: marker.x + marker.radius + geometry.trackMapPenaltyBadgeGap,
          y: marker.y - geometry.trackMapPenaltyBadgeDiameter,
          width: geometry.trackMapPenaltyBadgeDiameter,
          height: geometry.trackMapPenaltyBadgeDiameter
        },
        fontSize: geometry.trackMapPenaltyBadgeFontSize,
        fill: rgba(157, 24, 35, 255)
      }
    })
  };
}

function telemetryIsAvailable(live) {
  if (live?.isConnected === false || live?.isCollecting === false) {
    return false;
  }

  const lastUpdated = Date.parse(live?.lastUpdatedAtUtc || '');
  if (!Number.isFinite(lastUpdated)) {
    return false;
  }

  return Date.now() - lastUpdated <= 2500;
}

function garageCoverDisplayModel(page, live, settings) {
  const garageVisible = live?.models?.raceEvents?.isGarageVisible === true;
  const browserSettings = settings?.garageCover || settings || {};
  const detection = garageCoverDetection(live, garageVisible);
  const shouldCover = detection.isFresh === true && garageVisible;
  const status = detection.displayText;
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status,
    headerItems: [],
    source: 'source: garage telemetry/settings',
    bodyKind: 'garage-cover',
    shouldRender: shouldCover,
    garageCover: {
      shouldCover,
      browserSettings,
      detection
    }
  };
}

function streamChatDisplayModel(page, live, settings) {
  const streamSettings = settings?.streamChat || settings || {};
  const browserSettings = {
    provider: streamSettings.provider || 'none',
    isConfigured: streamSettings.isConfigured === true,
    streamlabsWidgetUrl: streamSettings.streamlabsWidgetUrl ?? null,
    twitchChannel: streamSettings.twitchChannel ?? null,
    status: streamSettings.status || 'not_configured',
    contentOptions: streamSettings.contentOptions || defaultStreamChatContentOptions()
  };
  const replayRows = normalizeStreamChatRows(streamSettings.replayRows || streamSettings.rows);
  const isTwitch = browserSettings.isConfigured && browserSettings.provider === 'twitch' && browserSettings.twitchChannel;
  const isStreamlabs = browserSettings.isConfigured && browserSettings.provider === 'streamlabs';
  const message = !browserSettings.isConfigured
    ? streamChatStatusText(browserSettings.status)
    : isTwitch
      ? `Connecting to #${browserSettings.twitchChannel}...`
      : isStreamlabs
        ? 'Streamlabs is browser-source only in this build.'
        : 'Stream chat provider unavailable.';
  const status = replayRows.length > 0
    ? streamSettings.replayStatus || 'replay chat'
    : !browserSettings.isConfigured
      ? 'chat source not configured'
    : isTwitch
      ? 'connecting | twitch'
      : isStreamlabs
        ? 'streamlabs browser-source only'
        : 'chat provider not configured';
  const rows = replayRows.length > 0
    ? replayRows
    : [{ name: 'TMR', text: message, kind: isStreamlabs || (browserSettings.isConfigured && !isTwitch) ? 'error' : 'system' }];
  return {
    ...emptyDisplayModel(page.page.id, page.title),
    status,
    headerItems: [],
    source: '',
    bodyKind: 'stream-chat',
    streamChat: {
      settings: browserSettings,
      rows
    }
  };
}

function browserStatus(headerItems, fallback) {
  return fallback;
}

function normalizeStreamChatRows(rows) {
  return (Array.isArray(rows) ? rows : [])
    .map((row) => {
      const normalized = {
        name: String(row?.name || 'chat'),
        text: String(row?.text || ''),
        kind: ['message', 'notice', 'system', 'error'].includes(String(row?.kind || '').toLowerCase())
          ? String(row.kind).toLowerCase()
          : 'message',
        source: String(row?.source || ''),
        authorColorHex: /^#[0-9a-f]{6}$/i.test(String(row?.authorColorHex || ''))
          ? String(row.authorColorHex).toUpperCase()
          : null,
        metadata: Array.isArray(row?.metadata)
          ? row.metadata.map((item) => String(item)).filter(Boolean)
          : [],
        badges: Array.isArray(row?.badges)
          ? row.badges
              .map((badge) => ({
                id: String(badge?.id || badge?.label || '').trim(),
                version: String(badge?.version || '').trim(),
                label: String(badge?.label || badge?.id || '').trim(),
                roomId: badge?.roomId == null ? null : String(badge.roomId).trim()
              }))
              .filter((badge) => badge.label.length > 0)
          : [],
        segments: Array.isArray(row?.segments)
          ? row.segments
              .map((segment) => ({
                kind: String(segment?.kind || 'text').toLowerCase() === 'emote' ? 'emote' : 'text',
                text: String(segment?.text || ''),
                imageUrl: typeof segment?.imageUrl === 'string' ? segment.imageUrl : null
              }))
              .filter((segment) => segment.text.length > 0 || segment.imageUrl)
          : [{ kind: 'text', text: String(row?.text || ''), imageUrl: null }]
      };
      const twitch = normalizeStreamChatTwitchPayload(row?.twitch);
      if (twitch) {
        normalized.twitch = twitch;
      }
      return normalized;
    })
    .filter((row) => row.text.length > 0)
    .slice(-Math.max(1, Math.round(overlayGeometry().streamChat?.maxRows ?? 36)));
}

function normalizeStreamChatTwitchPayload(value) {
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    return null;
  }

  try {
    return JSON.parse(JSON.stringify(value));
  } catch {
    return null;
  }
}

function defaultStreamChatContentOptions() {
  return {
    showAuthorColor: true,
    showBadges: true,
    showBits: true,
    showFirstMessage: true,
    showReplies: true,
    showTimestamps: true,
    showEmotes: true,
    showAlerts: true,
    showMessageIds: false
  };
}

function garageCoverDetection(live, garageVisible) {
  if (live?.isConnected === false) {
    return { state: 'iracing_disconnected', displayText: 'iRacing disconnected', isFresh: false };
  }

  if (live?.isCollecting === false || live?.models?.raceEvents?.hasData === false) {
    return { state: 'waiting_for_telemetry', displayText: 'waiting for telemetry', isFresh: false };
  }

  const lastUpdated = Date.parse(live?.lastUpdatedAtUtc || '');
  if (!Number.isFinite(lastUpdated)) {
    return { state: 'waiting_for_telemetry', displayText: 'waiting for telemetry', isFresh: false };
  }

  if (Date.now() - lastUpdated > 2500) {
    return { state: 'telemetry_stale', displayText: 'telemetry stale', isFresh: false };
  }

  return {
    state: garageVisible ? 'garage_visible' : 'garage_hidden',
    displayText: garageVisible ? 'garage visible' : 'garage hidden',
    isFresh: true
  };
}

function isPlayerInCar(live) {
  const race = live?.models?.raceEvents || {};
  const reference = live?.models?.reference || {};
  const directory = live?.models?.driverDirectory || {};
  const playerCarIdx = Number.isFinite(reference.playerCarIdx) ? reference.playerCarIdx : directory.playerCarIdx;
  const focusCarIdx = Number.isFinite(reference.focusCarIdx) ? reference.focusCarIdx : directory.focusCarIdx;
  if (!Number.isFinite(playerCarIdx) || !Number.isFinite(focusCarIdx)) return false;
  if (reference.focusIsPlayer === false) return false;
  if (focusCarIdx !== playerCarIdx) {
    return false;
  }
  if (race.isInGarage === true || race.isGarageVisible === true || reference.isInGarage === true) {
    return false;
  }
  const hasRaceContext = race.hasData === true || reference.hasData === true;
  if (!hasRaceContext) return true;
  return race.isOnTrack === true || reference.isOnTrack === true;
}

function trackMapMarkers(live) {
  const rows = [
    ...(live?.models?.timing?.overallRows || []),
    ...(live?.models?.timing?.classRows || [])
  ];
  const reference = live?.models?.reference || {};
  const scoringRows = live?.models?.scoring?.rows || [];
  const scoringByCarIdx = new Map(scoringRows.map((row) => [row.carIdx, row]));
  const referenceCarIdx = live?.models?.reference?.focusCarIdx
    ?? live?.models?.timing?.focusCarIdx
    ?? live?.models?.driverDirectory?.focusCarIdx;
  const allowNonGridTimingMarkers = trackMapAllowsNonGridTimingMarkers(live);
  const markers = new Map();
  for (const row of rows) {
    if (row.hasSpatialProgress === false || !Number.isFinite(row.lapDistPct) || row.lapDistPct < 0) continue;
    const scoringRow = scoringByCarIdx.get(row.carIdx) || null;
    const isFocus = row.isFocus === true || row.carIdx === referenceCarIdx || scoringRow?.isFocus === true;
    if (!isFocus && row.hasTakenGrid !== true && !allowNonGridTimingMarkers) continue;
    markers.set(row.carIdx, {
      carIdx: row.carIdx,
      lapDistPct: normalizeProgress(row.lapDistPct),
      isFocus,
      isPlayerFocus: trackMapIsPlayerFocus(reference, row.carIdx, isFocus, row.isPlayer === true || scoringRow?.isPlayer === true),
      classColorHex: scoringRow?.carClassColorHex || row.carClassColorHex || null,
      position: scoringRow?.classPosition ?? scoringRow?.overallPosition ?? row.classPosition ?? row.overallPosition ?? null,
      trackSurface: Number.isFinite(row.trackSurface) ? row.trackSurface : null,
      alertKind: isFocus ? null : row.trackMapAlertKind ?? row.alertKind ?? null,
      alertPulseProgress: isFocus ? 0 : row.trackMapAlertPulseProgress ?? row.alertPulseProgress ?? 0
    });
  }

  const referenceProgress = Number.isFinite(reference.lapDistPct) ? reference.lapDistPct : null;
  const referenceIsPlayerFocus = trackMapIsPlayerFocus(reference, referenceCarIdx, true, false);
  const referenceTrackSurface = referenceIsPlayerFocus && Number.isFinite(reference.playerTrackSurface)
    ? reference.playerTrackSurface
    : Number.isFinite(reference.trackSurface)
      ? reference.trackSurface
      : null;
  if (Number.isFinite(referenceCarIdx)
    && referenceProgress !== null
    && referenceProgress >= 0
    && (!referenceIsPlayerFocus
      || (reference.onPitRoad !== true
        && reference.playerOnPitRoad !== true
        && referenceTrackSurface !== 1
        && referenceTrackSurface !== 2))) {
    const existing = markers.get(referenceCarIdx);
    const focusRow = live?.models?.timing?.focusRow;
    const scoringRow = scoringByCarIdx.get(referenceCarIdx) || null;
    markers.set(referenceCarIdx, {
      carIdx: referenceCarIdx,
      lapDistPct: normalizeProgress(referenceProgress),
      isFocus: true,
      isPlayerFocus: trackMapIsPlayerFocus(
        reference,
        referenceCarIdx,
        true,
        existing?.isPlayerFocus === true || focusRow?.isPlayer === true || scoringRow?.isPlayer === true),
      classColorHex: existing?.classColorHex
        ?? scoringRow?.carClassColorHex
        ?? focusRow?.carClassColorHex
        ?? null,
      position: existing?.position
        ?? scoringRow?.classPosition
        ?? scoringRow?.overallPosition
        ?? focusRow?.classPosition
        ?? focusRow?.overallPosition
        ?? reference.classPosition
        ?? reference.overallPosition
        ?? null,
      trackSurface: referenceTrackSurface,
      alertKind: null,
      alertPulseProgress: 0
    });
  }

  return [...markers.values()].sort((left, right) => Number(left.isFocus) - Number(right.isFocus) || left.carIdx - right.carIdx);
}

function trackMapAllowsNonGridTimingMarkers(live) {
  const sessionType = String(live?.models?.session?.sessionType
    || live?.models?.session?.eventType
    || live?.models?.session?.sessionName
    || '').toLowerCase();
  return sessionType.includes('practice')
    || sessionType.includes('qualif')
    || sessionType.includes('offline testing');
}

function trackMapIsPlayerFocus(reference, carIdx, isFocus, fallback) {
  if (!isFocus) return false;
  const focusCarIdx = reference?.focusCarIdx;
  const playerCarIdx = reference?.playerCarIdx;
  if (Number.isFinite(focusCarIdx) && focusCarIdx === carIdx) {
    if (reference?.focusIsPlayer === true) return true;
    if (reference?.hasExplicitNonPlayerFocus === true) return false;
    return Number.isFinite(playerCarIdx) ? focusCarIdx === playerCarIdx : fallback === true;
  }

  return fallback === true || (Number.isFinite(playerCarIdx) && playerCarIdx === carIdx);
}

function trackMapRenderModel(live, settings) {
  const markers = trackMapMarkers(live);
  const sectors = live?.models?.trackMap?.sectors || [];
  const trackMap = settings?.trackMap ?? null;
  const internalOpacity = settings?.trackMapSettings?.internalOpacity ?? settings?.internalOpacity ?? 0;
  const showSectorBoundaries = settings?.trackMapSettings?.showSectorBoundaries ?? settings?.showSectorBoundaries ?? true;
  const hasGeneratedTrackMap = hasGeneratedTrackMapAsset(trackMap);
  const primitives = hasGeneratedTrackMap
    ? generatedTrackMapPrimitives(trackMap, sectors, internalOpacity, showSectorBoundaries)
    : circleTrackMapPrimitives(sectors, internalOpacity, showSectorBoundaries);
  return {
    width: 360,
    height: 360,
    isAvailable: true,
    mapKind: hasGeneratedTrackMap ? 'generated' : 'circle',
    primitives,
    markers: markers.map((marker) => trackMapRenderMarker(marker, trackMap))
  };
}

function hasGeneratedTrackMapAsset(trackMap) {
  return (trackMap?.racingLine?.points || [])
    .filter((point) => Number.isFinite(point?.x) && Number.isFinite(point?.y))
    .length >= 3;
}

function generatedTrackMapPrimitives(trackMap, sectors, internalOpacity, showSectorBoundaries) {
  const transform = trackMapTransform(trackMap);
  if (!transform) return circleTrackMapPrimitives(sectors, internalOpacity, showSectorBoundaries);
  const racing = renderPath(trackMap.racingLine, transform);
  const primitives = [];
  if (trackMap.racingLine?.closed === true && racing.length >= 3) {
    primitives.push(primitivePath(racing, true, trackInteriorFill(internalOpacity), null, 0));
  }
  primitives.push(
    primitivePath(racing, trackMap.racingLine?.closed === true, null, rgba(255, 255, 255, 82), 11),
    primitivePath(racing, trackMap.racingLine?.closed === true, null, rgba(222, 237, 245, 255), 4.4));
  for (const sector of sectors.filter(hasTrackMapHighlight)) {
    for (const range of segmentRanges(sector.startPct, sector.endPct)) {
      const points = renderSegment(trackMap.racingLine, transform, range.startPct, range.endPct);
      if (points.length >= 2) {
        primitives.push(primitivePath(points, false, null, sectorHighlightColor(sector.highlight), 5.8));
      }
    }
  }
  if (showSectorBoundaries) {
    for (const boundary of boundaryMarkers(sectors)) {
      const tick = geometryBoundaryTick(trackMap.racingLine, transform, boundary.progress);
      if (tick) addBoundaryPrimitives(primitives, tick.start, tick.end, isStartFinish(boundary.progress), boundary.highlight);
    }
  }
  if (trackMap?.pitLane?.points?.length >= 2) {
    primitives.push(primitivePath(renderPath(trackMap.pitLane, transform), false, null, rgba(98, 199, 255, 190), 2.2));
  }
  return primitives;
}

function circleTrackMapPrimitives(sectors, internalOpacity, showSectorBoundaries) {
  const rect = { x: 20, y: 20, width: 320, height: 320 };
  const primitives = [
    primitiveEllipse(rect, trackInteriorFill(internalOpacity), null, 0),
    primitiveEllipse(rect, null, rgba(255, 255, 255, 82), 11),
    primitiveEllipse(rect, null, rgba(222, 237, 245, 255), 4.4)
  ];
  for (const sector of sectors.filter(hasTrackMapHighlight)) {
    for (const range of segmentRanges(sector.startPct, sector.endPct)) {
      primitives.push({
        kind: 'arc',
        points: [],
        closed: false,
        rect,
        startDegrees: range.startPct * 360 - 90,
        sweepDegrees: (range.endPct - range.startPct) * 360,
        fill: null,
        stroke: sectorHighlightColor(sector.highlight),
        strokeWidth: 5.8
      });
    }
  }
  if (showSectorBoundaries) {
    for (const boundary of boundaryMarkers(sectors)) {
      const progress = boundary.progress;
      const point = pointOnCircle(progress);
      const dx = point.x - 180;
      const dy = point.y - 180;
      const length = Math.max(0.001, Math.hypot(dx, dy));
      const half = boundaryTickLength(progress) / 2;
      addBoundaryPrimitives(
        primitives,
        { x: point.x - dx / length * half, y: point.y - dy / length * half },
        { x: point.x + dx / length * half, y: point.y + dy / length * half },
        isStartFinish(progress),
        boundary.highlight);
    }
  }
  return primitives;
}

function trackMapRenderMarker(marker, trackMap) {
  const transform = hasGeneratedTrackMapAsset(trackMap) ? trackMapTransform(trackMap) : null;
  const point = transform ? pointOnGeometry(trackMap.racingLine, transform, marker.lapDistPct) : pointOnCircle(marker.lapDistPct);
  const label = Number.isFinite(marker.position) && marker.position > 0 ? String(marker.position) : null;
  const labelFontSize = marker.isFocus ? 7.6 : 5.4;
  const radius = label
    ? marker.isFocus
      ? Math.max(5.7, 5.1 + label.length * 2.9)
      : Math.max(5.7, 3.9 + Math.max(0, label.length - 2) * 1.9)
    : marker.isFocus ? 5.7 : 4.8;
  const alertPulseProgress = marker.alertKind === 'off-track'
    ? Math.max(0, Math.min(1, finiteNumberOr(marker.alertPulseProgress, 0.25)))
    : 0;
  const alertActive = marker.alertKind === 'off-track';
  const alertRingRadius = alertActive ? radius + 3.2 + 5.2 * alertPulseProgress : 0;
  const alertRingAlpha = alertActive ? Math.round(230 - alertPulseProgress * 140) : 0;
  return {
    carIdx: marker.carIdx,
    x: point.x,
    y: point.y,
    radius,
    isFocus: marker.isFocus,
    isPlayerFocus: marker.isPlayerFocus === true,
    fill: marker.alertKind === 'off-track'
      ? rgba(255, 218, 89, 255)
      : classBorderColor(marker.classColorHex, 1),
    stroke: rgba(8, 14, 18, 230),
    strokeWidth: marker.isFocus ? 2 : 1.4,
    label,
    labelColor: rgba(5, 13, 17, 255),
    labelFontSize,
    alertKind: alertActive ? 'off-track' : null,
    alertPulseProgress,
    alertRingRadius,
    alertRingStroke: alertActive ? rgba(255, 247, 210, alertRingAlpha) : null,
    alertRingStrokeWidth: 2.3
  };
}

function trackMapTransform(trackMap) {
  const points = [
    ...(trackMap?.racingLine?.points || []),
    ...(trackMap?.pitLane?.points || [])
  ].filter((point) => Number.isFinite(point.x) && Number.isFinite(point.y));
  if (!points.length) return null;
  const minX = Math.min(...points.map((point) => point.x));
  const maxX = Math.max(...points.map((point) => point.x));
  const minY = Math.min(...points.map((point) => point.y));
  const maxY = Math.max(...points.map((point) => point.y));
  const width = Math.max(1, maxX - minX);
  const height = Math.max(1, maxY - minY);
  const scale = Math.min(320 / width, 320 / height);
  return {
    minX,
    maxY,
    scale,
    left: 20 + (320 - width * scale) / 2,
    top: 20 + (320 - height * scale) / 2
  };
}

function finiteNumberOr(value, fallback) {
  const number = Number(value);
  return Number.isFinite(number) ? number : fallback;
}

function mapTrackPoint(point, transform) {
  return {
    x: transform.left + (point.x - transform.minX) * transform.scale,
    y: transform.top + (transform.maxY - point.y) * transform.scale
  };
}

function renderPath(geometry, transform) {
  return (geometry?.points || []).map((point) => mapTrackPoint(point, transform));
}

function renderSegment(geometry, transform, startPct, endPct) {
  const start = pointOnGeometry(geometry, transform, startPct);
  const end = pointOnGeometry(geometry, transform, endPct);
  if (!start || !end) return [];
  return [
    start,
    ...(geometry?.points || [])
      .filter((point) => point.lapDistPct > startPct && point.lapDistPct < endPct)
      .map((point) => mapTrackPoint(point, transform)),
    end
  ];
}

function pointOnGeometry(geometry, transform, progress) {
  const points = geometry?.points || [];
  if (!points.length) return pointOnCircle(progress);
  const pct = normalizeProgress(progress);
  for (let index = 1; index < points.length; index += 1) {
    const previous = points[index - 1];
    const current = points[index];
    if (pct >= previous.lapDistPct && pct <= current.lapDistPct) {
      return interpolateTrackPoint(previous, current, pct, transform);
    }
  }
  if (geometry.closed) {
    const previous = points[points.length - 1];
    const current = { ...points[0], lapDistPct: points[0].lapDistPct + 1 };
    const target = pct < previous.lapDistPct ? pct + 1 : pct;
    return interpolateTrackPoint(previous, current, target, transform);
  }
  return mapTrackPoint(points[0], transform);
}

function interpolateTrackPoint(previous, current, target, transform) {
  const span = current.lapDistPct - previous.lapDistPct;
  const ratio = span <= 0 ? 0 : Math.max(0, Math.min(1, (target - previous.lapDistPct) / span));
  return mapTrackPoint({
    x: previous.x + (current.x - previous.x) * ratio,
    y: previous.y + (current.y - previous.y) * ratio
  }, transform);
}

function geometryBoundaryTick(geometry, transform, progress) {
  const center = pointOnGeometry(geometry, transform, progress);
  const before = pointOnGeometry(geometry, transform, progress - 0.002);
  const after = pointOnGeometry(geometry, transform, progress + 0.002);
  const dx = after.x - before.x;
  const dy = after.y - before.y;
  const length = Math.max(0.001, Math.hypot(dx, dy));
  const normalX = -dy / length;
  const normalY = dx / length;
  const half = boundaryTickLength(progress) / 2;
  return {
    start: { x: center.x - normalX * half, y: center.y - normalY * half },
    end: { x: center.x + normalX * half, y: center.y + normalY * half }
  };
}

function pointOnCircle(progress) {
  const angle = normalizeProgress(progress) * Math.PI * 2 - Math.PI / 2;
  return { x: 180 + Math.cos(angle) * 160, y: 180 + Math.sin(angle) * 160 };
}

function primitivePath(points, closed, fill, stroke, strokeWidth) {
  return { kind: 'path', points, closed, rect: null, startDegrees: 0, sweepDegrees: 0, fill, stroke, strokeWidth };
}

function primitiveEllipse(rect, fill, stroke, strokeWidth) {
  return { kind: 'ellipse', points: [], closed: false, rect, startDegrees: 0, sweepDegrees: 0, fill, stroke, strokeWidth };
}

function addBoundaryPrimitives(primitives, start, end, isStartFinishLine, highlight = 'none') {
  if (isStartFinishLine) {
    primitives.push(primitiveLine(start, end, rgba(5, 9, 14, 210), 5.8));
    primitives.push(primitiveLine(start, end, boundaryHighlightColor(highlight) || rgba(255, 209, 91, 255), 3.2));
    primitives.push(primitiveLine(start, end, rgba(255, 247, 255, 235), 1.2));
    return;
  }
  primitives.push(primitiveLine(start, end, boundaryHighlightColor(highlight) || rgba(0, 232, 255, 255), 2.2));
}

function primitiveLine(start, end, stroke, strokeWidth) {
  return { kind: 'line', points: [start, end], closed: false, rect: null, startDegrees: 0, sweepDegrees: 0, fill: null, stroke, strokeWidth };
}

function segmentRanges(startPct, endPct) {
  const start = normalizeProgress(startPct);
  const end = endPct >= 1 ? 1 : normalizeProgress(endPct);
  if (end <= start && endPct < 1) return [{ startPct: start, endPct: 1 }, { startPct: 0, endPct: end }];
  return [{ startPct: start, endPct: Math.max(0, Math.min(1, end)) }];
}

function boundaryMarkers(sectors) {
  if (!Array.isArray(sectors) || sectors.length < 2) return [];
  const seen = new Set();
  return sectors.map((sector) => ({
    progress: sector.endPct >= 1 ? 1 : normalizeProgress(sector.endPct),
    highlight: sector.boundaryHighlight || 'none'
  })).filter((boundary) => {
    const progress = normalizeProgress(boundary.progress);
    const key = Math.round(progress * 100000);
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

function hasTrackMapHighlight(sector) {
  return sector?.highlight === 'personal-best' || sector?.highlight === 'best-lap';
}

function sectorHighlightColor(highlight) {
  return highlight === 'best-lap' ? rgba(182, 92, 255, 255) : rgba(80, 214, 124, 255);
}

function boundaryHighlightColor(highlight) {
  return hasTrackMapHighlight({ highlight }) ? sectorHighlightColor(highlight) : null;
}

function trackInteriorFill(opacity) {
  const alpha = Math.round(150 * Math.max(0, Math.min(1, opacity)));
  return alpha <= 0 ? null : rgba(9, 14, 18, alpha);
}

function boundaryTickLength(progress) {
  return isStartFinish(progress) ? 17 * 1.45 : 17;
}

function isStartFinish(progress) {
  const normalized = normalizeProgress(progress);
  return normalized <= 0.0005 || normalized >= 0.9995;
}

function normalizeProgress(value) {
  const normalized = value % 1;
  return normalized < 0 ? normalized + 1 : normalized;
}

function streamChatStatusText(status) {
  switch (status) {
    case 'missing_or_invalid_streamlabs_url':
      return 'Choose Streamlabs and paste a valid Streamlabs Chat Box widget URL.';
    case 'missing_or_invalid_twitch_channel':
      return 'Choose Twitch and enter a valid public channel name.';
    default:
      return 'Choose Streamlabs or Twitch in the Stream Chat settings tab.';
  }
}

function normalizeRoute(route) {
  const text = String(route || '').trim().toLowerCase();
  return text.endsWith('/') && text.length > 1 ? text.slice(0, -1) : text;
}

function normalizePreviewMode(mode) {
  const normalized = String(mode || '').trim().toLowerCase();
  return ['practice', 'qualifying', 'race'].includes(normalized) ? normalized : 'off';
}

function sessionKey(label) {
  const normalized = String(label || '').trim().toLowerCase();
  if (normalized === 'test') return 'practice';
  return normalized === 'qual' ? 'qualifying' : normalized;
}

function themeCssVariables() {
  const contract = JSON.parse(readFileSync(resolve(repoRoot, 'shared/tmr-overlay-contract.json'), 'utf8'));
  const colors = contract.design.v2.colors;
  const variables = [
    ['--tmr-surface', colors.surface],
    ['--tmr-surface-inset', colors.surfaceInset],
    ['--tmr-surface-raised', colors.surfaceRaised],
    ['--tmr-title', colors.titleBar],
    ['--tmr-border', colors.border],
    ['--tmr-border-muted', colors.borderMuted],
    ['--tmr-text', colors.textPrimary],
    ['--tmr-text-rgb', colors.textPrimary],
    ['--tmr-text-secondary', colors.textSecondary],
    ['--tmr-text-secondary-rgb', colors.textSecondary],
    ['--tmr-text-muted', colors.textMuted],
    ['--tmr-text-muted-rgb', colors.textMuted],
    ['--tmr-text-dim', colors.textDim],
    ['--tmr-text-dim-rgb', colors.textDim],
    ['--tmr-cyan', colors.cyan],
    ['--tmr-cyan-rgb', colors.cyan],
    ['--tmr-magenta', colors.magenta],
    ['--tmr-magenta-rgb', colors.magenta],
    ['--tmr-amber', colors.amber],
    ['--tmr-amber-rgb', colors.amber],
    ['--tmr-green', colors.green],
    ['--tmr-green-rgb', colors.green],
    ['--tmr-orange', colors.orange],
    ['--tmr-orange-rgb', colors.orange],
    ['--tmr-error', colors.error],
    ['--tmr-error-rgb', colors.error],
    ['--tmr-best-lap', colors.bestLapSector],
    ['--tmr-track-line', colors.trackLine],
    ['--tmr-start-finish-boundary', colors.startFinishBoundary],
    ['--tmr-start-finish-boundary-shadow', colors.startFinishBoundaryShadow]
  ];
  return variables.map(([name, value]) => `      ${name}: ${name.endsWith('-rgb') ? rgbTuple(value) : cssColor(value)};`).join('\n');
}

function cssColor(value) {
  const match = /^#([0-9a-f]{6})([0-9a-f]{2})?$/i.exec(value);
  if (!match) return value;
  if (!match[2]) return `#${match[1].toLowerCase()}`;
  const rgb = Number.parseInt(match[1], 16);
  const alpha = Number.parseInt(match[2], 16) / 255;
  return `rgba(${(rgb >> 16) & 255}, ${(rgb >> 8) & 255}, ${rgb & 255}, ${Number(alpha.toFixed(3))})`;
}

function rgbTuple(value) {
  const match = /^#([0-9a-f]{6})/i.exec(value);
  if (!match) return value;
  const rgb = Number.parseInt(match[1], 16);
  return `${(rgb >> 16) & 255}, ${(rgb >> 8) & 255}, ${rgb & 255}`;
}
