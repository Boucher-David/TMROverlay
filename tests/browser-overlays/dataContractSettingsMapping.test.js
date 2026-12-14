import { describe, expect, it } from 'vitest';
import { JSDOM } from 'jsdom';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import {
  repoRoot,
  renderAppValidatorReviewHtml,
  sdkChromeOptions
} from '../../tools/browser-review/overlay-assets.js';

const snapshotSettings = JSON.parse(readFileSync(
  resolve(repoRoot, 'fixtures/data-contracts/v0.19.0/settings/settings.json'),
  'utf8'));

describe('data contract settings mapping', () => {
  it('maps the latest release snapshot into browser review overlay controls', () => {
    const reviewState = reviewStateFromSnapshot(snapshotSettings);
    const dom = new JSDOM(renderAppValidatorReviewHtml({
      selectedTab: 'standings',
      selectedRegion: 'content',
      reviewState
    }), {
      pretendToBeVisual: true,
      runScripts: 'dangerously',
      url: 'http://localhost:8765/review/app?tab=standings&region=content'
    });

    const config = JSON.parse(dom.window.document.getElementById('settings-app-config').textContent);
    expect(config.unitSystem).toBe('Imperial');
    expect(dom.window.document.querySelector('h1')?.textContent).toBe('Standings');
    expect(dom.window.document.querySelector('.sidebar-tab.active')?.textContent).toBe('Standings');

    const standings = overlay(config, 'standings');
    expect(standings.enabled).toBe(true);
    expect(standings.scalePercent).toBe(115);
    expect(standings.opacityPercent).toBe(88);
    expect(standings.classSeparatorsEnabled).toBe(true);
    expect(standings.carsInClass).toBe(14);
    expect(standings.otherClassRows).toBe(0);
    expect(standings.headerRows).toEqual(['Time remaining', 'Lap progress', ...sdkChromeOptions.header.map(([, label]) => label)]);
    expect(standings.footerRows).toEqual(['Focus lap times', ...sdkChromeOptions.footer.map(([, label]) => label)]);
    expect(contentRow(standings, 'Class gap').enabled).toBe(false);
    expect(contentRow(standings, 'Driver').enabled).toBe(true);
    expect(contentRow(standings, 'Class strength of field').enabled).toBe(false);

    const relative = overlay(config, 'relative');
    expect(relative.carsEachSide).toBe(3);
    expect(contentRow(relative, 'Pit status').enabled).toBe(false);

    const fuel = overlay(config, 'fuel-calculator');
    expect(fuel.contentRows.map((row) => row.label)).toEqual(['Plan', 'Fuel', 'Stint targets', 'Fuel range', 'Fuel usage', 'Model readiness']);
    expect(fuel.footerRows).toEqual(sdkChromeOptions.footer.map(([, label]) => label));

    const sessionWeather = overlay(config, 'session-weather');
    expect(contentRow(sessionWeather, 'Total time').enabled).toBe(false);
    expect(contentRow(sessionWeather, 'Event type').enabled).toBe(false);
    expect(contentRow(sessionWeather, 'Car').enabled).toBe(true);
    expect(contentRow(sessionWeather, 'Laps total').enabled).toBe(true);
    expect(contentRow(sessionWeather, 'Facing wind').enabled).toBe(true);
    expect(sessionWeather.footerRows).toEqual(sdkChromeOptions.footer.map(([, label]) => label));

    const pitService = overlay(config, 'pit-service');
    expect(contentRow(pitService, 'Pressure').enabled).toBe(true);
    expect(contentRow(pitService, 'Fast repairs available').enabled).toBe(true);
    expect(pitService.footerRows).toEqual(sdkChromeOptions.footer.map(([, label]) => label));

    for (const id of ['car-radar', 'flags', 'stream-chat']) {
      expect(overlay(config, id).headerRows).toEqual([]);
      expect(overlay(config, id).footerRows).toEqual([]);
    }

    const inputState = overlay(config, 'input-state');
    expect(contentRow(inputState, 'Brake trace').enabled).toBe(true);
    expect(contentRow(inputState, 'Speed').enabled).toBe(true);

    const carRadar = overlay(config, 'car-radar');
    expect(carRadar.contentRows).toEqual([]);
    expect(carRadar.showMulticlassWarning).toBe(true);
    expect(carRadar.multiclassWarningSeconds).toBe(5);
    expect(carRadar.radarVisibilitySeconds).toBe(2);

    const gap = overlay(config, 'gap-to-leader');
    expect(gap.carsAhead).toBe(4);
    expect(gap.carsBehind).toBe(4);

    const trackMap = overlay(config, 'track-map');
    expect(trackMap.content['track-map.build-from-telemetry']).toBe(true);
    expect(contentRow(trackMap, 'Sector boundaries').enabled).toBe(true);

    const streamChat = overlay(config, 'stream-chat');
    expect(streamChat.provider).toBe('twitch');
    expect(streamChat.twitchChannel).toBe('techmatesracing');
    expect(contentRow(streamChat, 'Emotes').enabled).toBe(true);
    expect(contentRow(streamChat, 'Message IDs').enabled).toBe(false);

    const garageCover = overlay(config, 'garage-cover');
    expect(garageCover.garageHasImage).toBe(true);
    expect(garageCover.garagePreviewVisible).toBe(true);
    expect(garageCover.contentRows).toEqual([]);

    const flags = overlay(config, 'flags');
    expect(contentRow(flags, 'White / checkered / final laps').enabled).toBe(true);

    dom.window.close();
  });
});

function reviewStateFromSnapshot(settings) {
  return {
    unitSystem: settings.general?.unitSystem || 'Metric',
    overlays: Object.fromEntries((settings.overlays || []).map((overlay) => [
      overlay.id,
      overlayReviewState(overlay)
    ]))
  };
}

function overlayReviewState(overlay) {
  const options = overlay.options || {};
  return {
    enabled: overlay.enabled === true,
    scalePercent: Math.round(Number(overlay.scale || 1) * 100),
    opacityPercent: Math.round(Number(overlay.opacity || 1) * 100),
    content: contentState(options),
    chrome: chromeState(options),
    provider: options['stream-chat.provider'] || 'twitch',
    twitchChannel: options['stream-chat.twitch-channel'] || 'techmatesracing',
    streamlabsWidgetUrl: options['stream-chat.streamlabs-url'] || '',
    carsInClass: integerOption(options['standings.cars-in-class'], 14),
    otherClassRows: integerOption(options['standings.other-class-rows'], 2),
    carsEachSide: integerOption(options['relative.cars-each-side'], 3),
    carsAhead: integerOption(options['gap.cars-ahead'], 5),
    carsBehind: integerOption(options['gap.cars-behind'], 5),
    multiclassWarningSeconds: integerOption(options['radar.multiclass-warning-seconds'], 5),
    radarVisibilitySeconds: integerOption(options['radar.visibility-seconds'], 2),
    garageHasImage: Boolean(options['garage-cover.image-path']),
    garagePreviewVisible: Boolean(options['garage-cover.preview-until-utc'])
  };
}

function contentState(options) {
  return Object.fromEntries(Object.entries(options).map(([key, value]) => [
    key,
    value !== 'false'
  ]));
}

function chromeState(options) {
  const chrome = {
    header: {
      'Time remaining': {}
    },
    footer: {}
  };
  for (const [key, value] of Object.entries(options)) {
    const enabled = value !== 'false';
    const match = /^chrome\.header\.time-remaining\.(test|practice|qualifying|race)$/.exec(key);
    if (!match) continue;

    const [, session] = match;
    chrome.header['Time remaining'][session === 'test' ? 'practice' : session] = enabled;
  }

  return chrome;
}

function integerOption(value, fallback) {
  const parsed = Number.parseInt(value, 10);
  return Number.isFinite(parsed) ? parsed : fallback;
}

function overlay(config, id) {
  const match = config.overlays.find((candidate) => candidate.id === id);
  if (!match) {
    throw new Error(`Missing overlay config for ${id}`);
  }

  return match;
}

function contentRow(overlay, label) {
  const match = overlay.contentRows.find((row) => row.label === label);
  if (!match) {
    throw new Error(`Missing ${overlay.id} content row ${label}`);
  }

  return match;
}
