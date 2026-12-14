    const page = {{PAGE_JSON}};
    const browserPageUrl = new URL(document.baseURI);
    const geometry = {{GEOMETRY_JSON}};
    const gapGraphGeometry = geometry?.gapGraph || {};
    const metricRowsGeometry = geometry?.metricRows || {};
    const tableGeometry = geometry.tableGeometry;
    const streamChatGeometry = geometry?.streamChat || {};
    const overlaySizesGeometry = geometry?.overlaySizes || {};
    const overlayEl = document.querySelector('.overlay');
    const headerEl = document.querySelector('.header');
    const statusEl = document.getElementById('status');
    const timeRemainingEl = document.getElementById('time-remaining');
    const headerItemsEl = document.querySelector('.header-items');
    const contentEl = document.getElementById('content');
    const sourceEl = document.getElementById('source');
    let modelRootOpacity = 1;
    const browserSourceClientId = browserSourceClientIdentity();
    const pitWallPanelId = browserPageUrl.searchParams.get('pitWallPanel');
    const pitWallEmbedded = Boolean(pitWallPanelId) && window.parent !== window;
    let pitWallPanelBatch;
    if (pitWallEmbedded) {
      document.body.classList.add('pit-wall-embedded');
      window.addEventListener('resize', fitPitWallPanel);
    }
    const browserSourceEventRepeatIntervalMilliseconds = 5000;
    let lastBrowserSourceEventKey = '';
    let lastBrowserSourceEventAtMilliseconds = 0;
    const browserOverlay = {
      module: null,
      register(module) {
        this.module = module;
      }
    };
    window.TmrBrowserOverlay = browserOverlay;

    function browserSourceClientIdentity() {
      const params = browserPageUrl.searchParams;
      const explicitClient = String(params.get('client') || params.get('tmrClient') || '').trim();
      const explicitKind = String(params.get('clientKind') || params.get('tmrClientKind') || '').trim().toLowerCase();
      const userAgent = String(window.navigator?.userAgent || '');
      const inferredKind = explicitKind
        || (/obs|obs-browser/i.test(userAgent) ? 'obs' : /edg\//i.test(userAgent) ? 'edge' : /chrome|chromium/i.test(userAgent) ? 'chrome' : userAgent ? 'other' : 'unknown');
      const idSeed = explicitClient || `${inferredKind}-${Math.random().toString(36).slice(2, 10)}`;
      return {
        id: idSeed.slice(0, 80),
        kind: inferredKind.slice(0, 32)
      };
    }

    function apiPath(path) {
      const url = new URL(path, browserPageUrl);
      const currentParams = browserPageUrl.searchParams;
      const forwardedQueryParameters = Array.isArray(page.forwardQueryParameters)
        ? page.forwardQueryParameters
        : [];
      for (const replayParam of forwardedQueryParameters) {
        const value = currentParams.get(replayParam);
        if (value !== null) {
          url.searchParams.set(replayParam, value);
        }
      }

      return `${url.pathname}${url.search}`;
    }

    window.TmrBrowserApiPath = apiPath;

    const formatSeconds = (value) => {
      if (!Number.isFinite(value)) return '--';
      const sign = value > 0 ? '+' : value < 0 ? '-' : '';
      const absolute = Math.abs(value);
      if (absolute >= 60) {
        const minutes = Math.floor(absolute / 60);
        const seconds = absolute - minutes * 60;
        return `${sign}${minutes}:${seconds.toFixed(1).padStart(4, '0')}`;
      }
      return `${sign}${absolute.toFixed(1)}`;
    };

    const formatNumber = (value, digits = 1) => Number.isFinite(value) ? value.toFixed(digits) : '--';
    const formatPercent = (value) => Number.isFinite(value) ? `${Math.round(value * 100)}%` : '--';
    const formatSpeed = (value) => Number.isFinite(value) ? `${Math.round(value * 3.6)} km/h` : '--';
    const escapeHtml = (value) => String(value ?? '').replace(/[&<>"']/g, (char) => ({
      '&': '&amp;',
      '<': '&lt;',
      '>': '&gt;',
      '"': '&quot;',
      "'": '&#39;'
    })[char]);
    const escapeAttribute = escapeHtml;

    const driverName = (row) => row?.driverName || row?.teamName || `Car ${row?.carIdx ?? '--'}`;
    const carNumber = (row) => row?.carNumber ? `#${String(row.carNumber).replace(/^#/, '')}` : `#${row?.carIdx ?? '--'}`;
    const themeColor = (name, fallback) => getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;
    const themeRgba = (name, alpha, fallback) => {
      const rgb = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
      return rgb ? `rgba(${rgb}, ${alpha})` : fallback;
    };
    function roundedRectPath(ctx, left, top, width, height, radius) {
      const r = Math.max(0, Math.min(radius, width / 2, height / 2));
      ctx.beginPath();
      ctx.moveTo(left + r, top);
      ctx.lineTo(left + width - r, top);
      ctx.quadraticCurveTo(left + width, top, left + width, top + r);
      ctx.lineTo(left + width, top + height - r);
      ctx.quadraticCurveTo(left + width, top + height, left + width - r, top + height);
      ctx.lineTo(left + r, top + height);
      ctx.quadraticCurveTo(left, top + height, left, top + height - r);
      ctx.lineTo(left, top + r);
      ctx.quadraticCurveTo(left, top, left + r, top);
      ctx.closePath();
    }
    function drawRoundedRect(ctx, left, top, width, height, radius, fillStyle, strokeStyle = null) {
      roundedRectPath(ctx, left, top, width, height, radius);
      if (fillStyle) {
        ctx.fillStyle = fillStyle;
        ctx.fill();
      }
      if (strokeStyle) {
        ctx.strokeStyle = strokeStyle;
        ctx.stroke();
      }
    }
    const parsedHexColors = new Map();
    const classHeaderStyles = new Map();

    function clamp01(value, fallback = 1) {
      const numeric = Number(value);
      return Number.isFinite(numeric) ? Math.max(0, Math.min(1, numeric)) : fallback;
    }

    function rootOpacityFromModel(model) {
      const numeric = Number(model?.rootOpacity);
      return Number.isFinite(numeric) ? Math.max(0, Math.min(1, numeric)) : 1;
    }

    function applyOverlayOpacity(visibilityAlpha = 1) {
      if (!overlayEl) return;
      overlayEl.style.opacity = String(clamp01(modelRootOpacity, 1) * clamp01(visibilityAlpha, 1));
    }

    function rowsTable(headers, rows) {
      if (!rows.length) {
        return '<div class="empty">Waiting for live rows.</div>';
      }
      const fixedWidth = headers.reduce((total, header) => total + columnWidth(header), 0);
      const tableStyle = fixedWidth > 0
        ? ` style="width:${fixedWidth}px; min-width:${fixedWidth}px; table-layout:fixed;"`
        : '';
      const colGroup = fixedWidth > 0
        ? `<colgroup>${headers.map((header) => `<col style="${columnWidthDeclaration(header)}">`).join('')}</colgroup>`
        : '';
      const headerHtml = headers.map((header, index) =>
        `<th${cellStyle(header, index === headers.length - 1)}>${escapeHtml(header.label)}</th>`).join('');
      const rowHtml = rows.map((row) => {
        const classes = [
          row.isFocus || row.isReference || row.isReferenceCar ? 'focus' : '',
          (row.isPit || row.onPitRoad) && !(row.isFocus || row.isReference || row.isReferenceCar) ? 'pit' : '',
          row.isPendingGrid ? 'pending-grid' : '',
          row.isPartial ? 'partial' : '',
          row.isPlaceholder ? 'placeholder' : '',
          lapRelationshipClass(row),
          row.carClassColorHex && !isClassHeaderRow(row) ? 'class-colored' : '',
          isClassHeaderRow(row) ? 'class-header' : ''
        ].filter(Boolean).join(' ');
        if (isClassHeaderRow(row)) {
          return `<tr class="${classes}"${classHeaderStyle(row)}><td colspan="${Math.max(1, headers.length)}">${classHeaderContent(row)}</td></tr>`;
        }

        const cells = headers.map((header, index) =>
          `<td${cellStyle(header, index === headers.length - 1, cellTone(row, index))}>${header.value(row)}</td>`).join('');
        return `<tr class="${classes}"${rowStyle(row)}>${cells}</tr>`;
      }).join('');
      return `<table${tableStyle}>${colGroup}<thead><tr>${headerHtml}</tr></thead><tbody>${rowHtml}</tbody></table>`;
    }

    function isClassHeaderRow(row) {
      return row?.rowKind === 'header' || row?.isClassHeader === true;
    }

    function lapRelationshipClass(row) {
      const delta = Number(row?.relativeLapDelta ?? row?.lapDeltaToReference);
      if (!Number.isFinite(delta) || delta === 0) return '';
      if (delta >= 2) return 'lap-ahead-2';
      if (delta === 1) return 'lap-ahead-1';
      if (delta === -1) return 'lap-behind-1';
      if (delta <= -2) return 'lap-behind-2';
      return '';
    }

    function classHeaderContent(row) {
      const title = escapeHtml(row?.headerTitle || row?.driverName || row?.className || row?.label || 'Class');
      const detail = row?.headerDetail
        ? escapeHtml(row.headerDetail)
        : [
          row?.rowCount ? formatCarCount(row.rowCount) : '',
          row?.estimatedLapsLabel || ''
        ].filter(Boolean).map(escapeHtml).join(' | ');
      return `
        <div class="class-header-band">
          <span class="class-header-title">${title}</span>
          <span class="class-header-detail">${detail}</span>
        </div>`;
    }

    function columnWidth(header) {
      const width = Number(header?.width);
      return Number.isFinite(width) && width > 0 ? Math.round(width) : 0;
    }

    function columnWidthDeclaration(header) {
      const width = columnWidth(header);
      if (width <= 0) return '';
      return `width:${width}px;`;
    }

    function cellStyle(header, isRightmost, tone = '') {
      const styles = [];
      const width = columnWidthDeclaration(header);
      if (width) styles.push(width);
      const align = ['left', 'right', 'center'].includes(header?.align) ? header.align : null;
      if (align) styles.push(`text-align:${align}`);
      const columnSize = columnWidth(header);
      const inset = columnSize > 0 && columnSize <= tableGeometry.compactCellMaxWidth
        ? tableGeometry.compactCellInsetX
        : columnSize > 0 && columnSize <= tableGeometry.mediumCellMaxWidth
          ? tableGeometry.mediumCellInsetX
          : tableGeometry.wideCellInsetX;
      const rightInset = isRightmost ? Math.max(inset, tableGeometry.rightmostCellInsetMin) : inset;
      styles.push(`padding-left:${inset}px`, `padding-right:${rightInset}px`);
      if (tone === 'best-lap') styles.push('color:var(--tmr-best-lap)');
      if (tone === 'personal-best') styles.push('color:var(--tmr-green)');
      return styles.length ? ` style="${styles.join(';')}"` : '';
    }

    function cellTone(row, columnIndex) {
      if (!Number.isInteger(columnIndex)) return '';
      const tones = Array.isArray(row?.cellTones) ? row.cellTones : [];
      return String(tones[columnIndex] || '').trim().toLowerCase();
    }

    function classHeaderStyle(row) {
      if (!isClassHeaderRow(row)) return '';
      return classColorStyle(row?.carClassColorHex);
    }

    function formatCarCount(value) {
      const count = Number(value);
      if (!Number.isFinite(count)) return '';
      return count === 1 ? '1 car' : `${count} cars`;
    }

    function rowStyle(row) {
      if (isClassHeaderRow(row)) return classHeaderStyle(row);
      const color = parseHexColor(row?.carClassColorHex);
      return color
        ? ` style="--row-class-accent: #${color.key}; --row-class-bg: rgba(${color.r}, ${color.g}, ${color.b}, ${row?.isPartial ? '0.055' : '0.13'});"`
        : '';
    }

    function classColorStyle(value) {
      const color = parseHexColor(value);
      if (!color) return '';
      if (classHeaderStyles.has(color.key)) return classHeaderStyles.get(color.key);
      const style = ` style="--class-header-bg: rgba(${color.r}, ${color.g}, ${color.b}, 0.28); --class-header-fg: #${color.key};"`;
      classHeaderStyles.set(color.key, style);
      return style;
    }

    function classColorCss(value, fallback = 'var(--tmr-text-secondary)') {
      const color = parseHexColor(value);
      return color ? `#${color.key}` : fallback;
    }

    function parseHexColor(value) {
      const match = /^(?:#|0x)?([0-9a-f]{6})$/i.exec(String(value || '').trim());
      if (!match) return null;
      const key = match[1].toUpperCase();
      if (parsedHexColors.has(key)) return parsedHexColors.get(key);
      const rgb = Number.parseInt(key, 16);
      const color = {
        key,
        r: (rgb >> 16) & 255,
        g: (rgb >> 8) & 255,
        b: rgb & 255
      };
      parsedHexColors.set(key, color);
      return color;
    }

    function metric(label, value) {
      return `<div class="metric"><div class="label">${escapeHtml(label)}</div><div class="value">${escapeHtml(value)}</div></div>`;
    }

    function toneClass(tone) {
      const normalized = String(tone || '').trim().toLowerCase();
      return ['live', 'modeled', 'normal', 'waiting', 'info', 'success', 'warning', 'error'].includes(normalized)
        ? normalized
        : 'normal';
    }

    function metricRow(row) {
      const tone = toneClass(row?.tone);
      const highlight = tone === 'info' ? ' highlight' : '';
      const segments = Array.isArray(row?.segments) ? row.segments : [];
      const hasSegments = segments.length > 0;
      const hasDirectionalSegment = segments.some((segment) => Number.isFinite(Number(segment?.rotationDegrees)));
      const rowColor = metricColorStyle(row?.rowColorHex || row?.carClassColorHex);
      const requestedSegmentCount = Number(row?.segmentColumnCount);
      const segmentColumnCount = Number.isInteger(requestedSegmentCount) && requestedSegmentCount >= segments.length
        ? requestedSegmentCount
        : segments.length;
      const valueHtml = hasSegments
        ? `<div class="value value-segments" style="--tmr-segment-count: ${Math.min(segmentColumnCount, metricGeometryNumber('maximumMetricSegmentColumns', 7))};">${segments.map(metricSegment).join('')}</div>`
        : `<div class="value">${escapeHtml(row?.value || '--')}</div>`;
      return `
        <div class="metric ${tone}${highlight}${hasSegments ? ' segmented' : ''}${hasDirectionalSegment ? ' directional' : ''}${rowColor ? ' class-colored' : ''}"${rowColor}>
          <div class="label">${escapeHtml(row?.label || '')}</div>
          ${valueHtml}
        </div>`;
    }

    function metricColorStyle(value) {
      const color = parseHexColor(value);
      return color
        ? ` style="--metric-accent: #${color.key}; --metric-bg: rgba(${color.r}, ${color.g}, ${color.b}, 0.13); --metric-border: rgba(${color.r}, ${color.g}, ${color.b}, 0.38);"`
        : '';
    }

    function metricSegment(segment) {
      const tone = toneClass(segment?.tone);
      const value = String(segment?.value || '--');
      const rotation = Number(segment?.rotationDegrees);
      const hasRotation = Number.isFinite(rotation);
      const colorStyle = segmentColorStyle(segment?.accentHex);
      const rotationStyle = hasRotation ? `--segment-rotation: ${rotation.toFixed(1)}deg;` : '';
      const style = colorStyle || rotationStyle ? ` style="${colorStyle}${rotationStyle}"` : '';
      const lengthClass = value.length > 14
        ? ' extra-long'
        : value.length > 11
          ? ' long'
          : '';
      const valueHtml = hasRotation
        ? `<span class="wind-arrow" aria-hidden="true"></span><span class="wind-label">${escapeHtml(value)}</span>`
        : escapeHtml(value);
      return `
        <div class="value-segment ${tone}${colorStyle ? ' custom-color' : ''}${hasRotation ? ' directional' : ''}${lengthClass}"${style}>
          <span class="segment-label">${escapeHtml(segment?.label || '')}</span>
          <span class="segment-value">${valueHtml}</span>
        </div>`;
    }

    function segmentColorStyle(value) {
      const color = parseHexColor(value);
      return color
        ? `--segment-accent: #${color.key}; --segment-accent-rgb: ${color.r}, ${color.g}, ${color.b};`
        : '';
    }

    function metricSection(section) {
      const rows = Array.isArray(section?.rows) ? section.rows : [];
      if (!rows.length) return '';
      return `
        <section class="metric-section">
          <div class="metric-section-title">${escapeHtml(section?.title || 'Details')}</div>
          <div class="metric-list">${rows.map(metricRow).join('')}</div>
        </section>`;
    }

    function gridSection(section) {
      const headers = Array.isArray(section?.headers)
        ? section.headers
        : ['Info', 'FL', 'FR', 'RL', 'RR'];
      const hasHeaders = headers.length > 0;
      const rows = Array.isArray(section?.rows) ? section.rows : [];
      if (!rows.length) return '';
      const columns = `repeat(${Math.max(1, headers.length)}, minmax(${metricGeometryNumber('metricGridCellMinimumWidth', 42)}px, 1fr))`;
      const headerHtml = hasHeaders ? headers
        .map((header, index) => {
          const text = index === 0 ? (section?.title || header || '') : (header || '');
          const classes = index === 0 ? 'tire-grid-header metric-section-title tire-grid-section-title' : 'tire-grid-header';
          return `<div class="${classes}">${escapeHtml(text)}</div>`;
        })
        .join('') : '';
      const titleHtml = !hasHeaders && section?.title
        ? `<div class="metric-section-title tire-grid-summary-title">${escapeHtml(section.title)}</div>`
        : '';
      const rowHtml = rows.map((row) => {
        const rowTone = toneClass(row?.tone);
        if (row?.summary) {
          return `<div class="tire-grid-summary ${rowTone}">${escapeHtml(row.summary)}</div>`;
        }
        const cells = Array.isArray(row?.cells) ? row.cells : [];
        const cellHtml = cells
          .slice(0, Math.max(0, headers.length - 1))
          .map((cell) => `<div class="${gridCellClass(cell)}">${escapeHtml(cell?.value || '--')}</div>`)
          .join('');
        return `
          <div class="tire-grid-row ${rowTone}">
            <div class="tire-grid-label">${escapeHtml(row?.label || '')}</div>
            ${cellHtml}
          </div>`;
      }).join('');
      return `
        <section class="metric-section">
          ${titleHtml}
          <div class="tire-grid" style="--tmr-grid-columns: ${escapeHtml(columns)};">
            ${hasHeaders ? `<div class="tire-grid-head">${headerHtml}</div>` : ''}
            ${rowHtml}
          </div>
        </section>`;
    }

    function gridCellClass(cell) {
      return [
        'tire-grid-cell',
        toneClass(cell?.tone),
        cell?.pitContext === true ? 'pit-context' : ''
      ].filter(Boolean).join(' ');
    }

    function chartSection(section) {
      const series = Array.isArray(section?.series) ? section.series : [];
      const notes = Array.isArray(section?.notes) ? section.notes : [];
      if (!series.length && !notes.length) return '';

      const viewWidth = 920;
      const viewHeight = 250;
      const plot = { left: 48, top: 16, width: 838, height: 174 };
      const yMin = Number.isFinite(Number(section?.yMin)) ? Number(section.yMin) : 0;
      const yMax = Number.isFinite(Number(section?.yMax)) && Number(section.yMax) > yMin ? Number(section.yMax) : 1;
      const yTicks = Array.isArray(section?.yTicks) && section.yTicks.length
        ? section.yTicks
        : [
            { value: yMax, label: formatNumber(yMax, 1) },
            { value: (yMin + yMax) / 2, label: formatNumber((yMin + yMax) / 2, 1) },
            { value: yMin, label: formatNumber(yMin, 1) }
          ];
      const gridLines = [0, 0.25, 0.5, 0.75, 1]
        .map((value) => {
          const x = plot.left + value * plot.width;
          const y = plot.top + (1 - value) * plot.height;
          return `
            <line class="sector-chart-grid" x1="${x.toFixed(1)}" y1="${plot.top}" x2="${x.toFixed(1)}" y2="${plot.top + plot.height}" />
            <line class="sector-chart-grid" x1="${plot.left}" y1="${y.toFixed(1)}" x2="${plot.left + plot.width}" y2="${y.toFixed(1)}" />`;
        })
        .join('');
      const paths = series
        .map((item, index) => {
          const path = sectorChartPath(item?.points, plot, yMin, yMax);
          if (!path) return '';
          const classes = [
            'sector-chart-line',
            `series-${index % 12}`,
            item?.degraded ? 'degraded' : '',
            toneClass(item?.tone)
          ].filter(Boolean).join(' ');
          return `<path class="${classes}" d="${path}" />`;
        })
        .join('');
      const trafficPaths = series
        .map((item, index) => sectorChartTrafficPaths(item?.points, item?.trafficIndexes, plot, yMin, yMax)
          .map((path) => `<path class="sector-chart-traffic-line series-${index % 12}" d="${path}" />`)
          .join(''))
        .join('');
      const trafficMarkers = series
        .map((item, index) => sectorChartTrafficMarkers(item?.points, item?.trafficIndexes, plot, yMin, yMax)
          .map((point) => `<circle class="sector-chart-traffic-marker series-${index % 12}" cx="${point.x}" cy="${point.y}" r="3.2"><title>traffic within 1s</title></circle>`)
          .join(''))
        .join('');
      const legend = series.length
        ? `<div class="sector-chart-legend">${series.map((item, index) => `
            <span class="sector-chart-legend-item">
              <span class="sector-chart-swatch series-${index % 12} ${item?.degraded ? 'degraded' : ''}"></span>
              <span>${escapeHtml(item?.label || `Lap ${index + 1}`)}</span>
            </span>`).join('')}</div>`
        : '';
      const noteHtml = notes.length
        ? `<div class="sector-chart-note">${escapeHtml(notes.join(' | '))}</div>`
        : '';
      const yTickHtml = yTicks
        .map((tick) => {
          const y = plot.top + (1 - sectorChartNormalizeY(tick?.value, yMin, yMax)) * plot.height;
          return `<text class="sector-chart-tick" x="8" y="${(y + 4).toFixed(1)}">${escapeHtml(tick?.label || formatNumber(Number(tick?.value), 1))}</text>`;
        })
        .join('');

      return `
        <section class="metric-section sector-chart-section">
          <div class="metric-section-title">${escapeHtml(section?.title || 'Sector shape')}</div>
          <div class="sector-chart-panel">
            <svg class="sector-chart-svg" viewBox="0 0 ${viewWidth} ${viewHeight}" role="img" aria-label="${escapeAttribute(section?.title || 'Sector shape chart')}">
              <text class="sector-chart-axis-label" x="${plot.left}" y="10">${escapeHtml(section?.yAxisLabel || 'projected L/lap')}</text>
              <text class="sector-chart-axis-label" x="${plot.left}" y="${viewHeight - 8}">lap distance</text>
              ${yTickHtml}
              <text class="sector-chart-tick" x="${plot.left}" y="${plot.top + plot.height + 16}">start</text>
              <text class="sector-chart-tick" x="${plot.left + plot.width - 30}" y="${plot.top + plot.height + 16}">finish</text>
              ${gridLines}
              <rect class="sector-chart-frame" x="${plot.left}" y="${plot.top}" width="${plot.width}" height="${plot.height}" />
              ${paths}
              ${trafficPaths}
              ${trafficMarkers}
            </svg>
            ${legend}
            ${noteHtml}
          </div>
        </section>`;
    }

    function sectorChartPath(points, plot, yMin, yMax) {
      const items = Array.isArray(points) ? points : [];
      const commands = items.map((point, index) => {
        const svgPoint = sectorChartSvgPoint(point, plot, yMin, yMax);
        return `${index === 0 ? 'M' : 'L'} ${svgPoint.x} ${svgPoint.y}`;
      });
      return commands.length >= 2 ? commands.join(' ') : '';
    }

    function sectorChartTrafficPaths(points, trafficIndexes, plot, yMin, yMax) {
      const items = Array.isArray(points) ? points : [];
      const traffic = sectorChartIndexSet(trafficIndexes);
      const segments = [];
      for (let index = 1; index < items.length; index += 1) {
        const sectorIndex = Number(items[index]?.sectorIndex);
        if (!Number.isFinite(sectorIndex) || !traffic.has(sectorIndex)) continue;
        const start = sectorChartSvgPoint(items[index - 1], plot, yMin, yMax);
        const end = sectorChartSvgPoint(items[index], plot, yMin, yMax);
        segments.push(`M ${start.x} ${start.y} L ${end.x} ${end.y}`);
      }
      return segments;
    }

    function sectorChartTrafficMarkers(points, trafficIndexes, plot, yMin, yMax) {
      const items = Array.isArray(points) ? points : [];
      const traffic = sectorChartIndexSet(trafficIndexes);
      return items
        .filter((point) => traffic.has(Number(point?.sectorIndex)))
        .map((point) => sectorChartSvgPoint(point, plot, yMin, yMax));
    }

    function sectorChartIndexSet(indexes) {
      return new Set((Array.isArray(indexes) ? indexes : [])
        .map((value) => Number(value))
        .filter((value) => Number.isFinite(value)));
    }

    function sectorChartSvgPoint(point, plot, yMin, yMax) {
      const x = plot.left + clampUnit(point?.x) * plot.width;
      const y = plot.top + (1 - sectorChartNormalizeY(point?.y, yMin, yMax)) * plot.height;
      return { x: x.toFixed(1), y: y.toFixed(1) };
    }

    function sectorChartNormalizeY(value, yMin, yMax) {
      const numeric = Number(value);
      if (!Number.isFinite(numeric) || yMax <= yMin) return 0;
      return clampUnit((numeric - yMin) / (yMax - yMin));
    }

    function clampUnit(value) {
      const numeric = Number(value);
      return Number.isFinite(numeric) ? Math.max(0, Math.min(1, numeric)) : 0;
    }

    async function fetchOverlayModel(overlayId) {
      if (pitWallEmbedded && typeof window.parent.TmrPitWallModel === 'function') {
        pitWallPanelBatch = window.parent.TmrPitWallModel(pitWallPanelId);
        return pitWallPanelBatch.model;
      }

      const url = new URL(apiPath(`/api/overlay-model/${encodeURIComponent(overlayId)}`), browserPageUrl);
      if (pitWallPanelId) url.searchParams.set('pitWallPanel', pitWallPanelId);
      const requestPath = url.pathname + url.search;
      const response = await fetch(requestPath, { cache: 'no-store' });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const payload = await response.json();
      const model = payload.model || null;
      if (pitWallEmbedded) publishPitWallPanelState(model);
      return model;
    }

    function fitPitWallPanel() {
      const sourceWidth = Math.max(overlayEl.offsetWidth, overlayEl.scrollWidth);
      const sourceHeight = Math.max(overlayEl.offsetHeight, overlayEl.scrollHeight);
      if (sourceWidth > 0 && sourceHeight > 0) {
        const fit = Math.min(window.innerWidth / sourceWidth, window.innerHeight / sourceHeight);
        if (fit > 0) overlayEl.style.zoom = String(Math.min(2, fit));
      }
    }

    function publishPitWallPanelState(model, error = null, duration = null) {
      const visible = model != null && model.shouldRender !== false && !error;
      const bounds = pitWallPanelBatch?.captureDiagnostics ? overlayEl.getBoundingClientRect() : null;
      window.parent.postMessage({
        type: 'tmr-pit-wall-panel',
        panel: pitWallPanelId,
        visible,
        status: error ? 'Panel unavailable' : model?.status || 'Waiting for telemetry',
        diagnostics: bounds ? {
          generatedAtUtc: pitWallPanelBatch.generatedAtUtc,
          visible, contentWidth: Math.round(bounds.width), contentHeight: Math.round(bounds.height),
          renderMilliseconds: duration, error: error?.name
        } : null
      }, browserPageUrl.origin);
    }

    function postBrowserSourceEvent(eventName, model = null, error = null) {
      if (pitWallEmbedded) return;
      const eventKey = [
        eventName,
        page.id,
        model?.shouldRender === false ? 'false' : model ? 'true' : 'null',
        model?.status || '',
        error?.message || ''
      ].join('|');
      const nowMilliseconds = Date.now();
      if (eventKey === lastBrowserSourceEventKey
        && eventName !== 'page-loaded'
        && nowMilliseconds - lastBrowserSourceEventAtMilliseconds < browserSourceEventRepeatIntervalMilliseconds) {
        return;
      }

      lastBrowserSourceEventKey = eventKey;
      lastBrowserSourceEventAtMilliseconds = nowMilliseconds;
      const payload = {
        event: eventName,
        overlayId: page.id || 'unknown',
        clientId: browserSourceClientId.id,
        clientKind: browserSourceClientId.kind,
        sourceUrl: browserPageUrl.pathname + browserPageUrl.search,
        shouldRender: model ? model.shouldRender !== false : null,
        status: model?.status || null,
        error: error?.message || null
      };
      fetch(apiPath('/api/browser-source-event'), {
        method: 'POST',
        cache: 'no-store',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      }).catch(() => {});
    }

    function renderOverlayModel(model) {
      updateOverlayRuntimeClasses(model);
      if (!model) {
        postBrowserSourceEvent('model-null');
        contentEl.hidden = false;
        contentEl.innerHTML = '<div class="empty">Waiting for overlay model.</div>';
        renderHeaderItems(null, 'waiting for model');
        clearFooterSource();
        return;
      }

      if (model.shouldRender === false) {
        postBrowserSourceEvent('model-hidden', model);
        modelRootOpacity = rootOpacityFromModel(model);
        applyOverlayOpacity(0);
        contentEl.hidden = false;
        contentEl.innerHTML = '';
        clearHeaderItems();
        clearFooterSource();
        return;
      }

      postBrowserSourceEvent('model-render', model);
      modelRootOpacity = rootOpacityFromModel(model);
      applyOverlayOpacity(1);
      const metrics = Array.isArray(model.metrics) ? model.metrics : [];
      const metricSections = Array.isArray(model.metricSections) ? model.metricSections : [];
      const gridSections = Array.isArray(model.gridSections) ? model.gridSections : [];
      const chartSections = Array.isArray(model.chartSections) ? model.chartSections : [];
      const rows = Array.isArray(model.rows) ? model.rows : [];
      const metricSectionHtml = metricSections.map(metricSection).join('');
      const sectionHtml = gridSections.map(gridSection).join('');
      const chartHtml = chartSections.map(chartSection).join('');
      contentEl.hidden = false;
      if (model.bodyKind === 'summary-table') {
        const summary = metrics.length
          ? `<div class="metric-list" style="margin-bottom: 10px;">${metrics.map(metricRow).join('')}</div>`
          : '';
        contentEl.innerHTML = summary + rowsTable(displayModelHeaders(model), rows);
      } else if (model.bodyKind === 'graph') {
        const showGraphMetrics = model.overlayId !== 'gap-to-leader' && metrics.length;
        const summary = showGraphMetrics
          ? `<div class="metric-list graph-metrics">${metrics.map(metricRow).join('')}</div>`
          : '';
        contentEl.innerHTML = `${summary}<div class="model-graph-panel"><canvas class="model-graph" aria-label="Gap trend graph"></canvas></div>`;
        drawOverlayGraph(contentEl.querySelector('.model-graph'), model);
      } else if (model.bodyKind === 'metrics') {
        const metricsHtml = metrics.length && !metricSectionHtml
          ? `<div class="metric-list">${metrics.map(metricRow).join('')}</div>`
          : '';
        const primaryHtml = `${metricsHtml}${metricSectionHtml}${sectionHtml}`;
        const bodyHtml = primaryHtml && chartHtml
          ? `<div class="fuel-workbench-layout"><div class="fuel-workbench-table">${primaryHtml}</div><div class="fuel-workbench-charts">${chartHtml}</div></div>`
          : `${primaryHtml}${chartHtml}`;
        contentEl.innerHTML = bodyHtml
          ? bodyHtml
          : '';
      } else {
        const headers = displayModelHeaders(model);
        if (headers.length === 0 && rows.length === 0) {
          contentEl.innerHTML = '';
          contentEl.hidden = true;
        } else {
          contentEl.innerHTML = rowsTable(headers, rows);
        }
      }

      renderHeaderItems(model, model.status || 'live');
      renderFooterSource(model);
    }

    function updateOverlayRuntimeClasses(model) {
      if (!overlayEl) return;
      overlayEl.classList.toggle('fuel-non-race', isFuelNonRaceModel(model));
      overlayEl.classList.toggle('laps-workbench', isFuelLapsWorkbenchModel(model));
      overlayEl.classList.toggle('fuel-v2-comparison', isFuelV2ComparisonModel(model));
      if (model?.overlayId === 'fuel-calculator') {
        overlayEl.style.setProperty('--fuel-content-height', `${fuelContentHeightForModel(model)}px`);
      } else {
        overlayEl.style.removeProperty('--fuel-content-height');
      }
      if (model?.overlayId === 'relative') {
        const size = relativeOverlaySizeForModel(model);
        overlayEl.style.setProperty('--relative-overlay-width', `${size.width}px`);
        overlayEl.style.setProperty('--relative-overlay-height', `${size.height}px`);
      } else {
        overlayEl.style.removeProperty('--relative-overlay-width');
        overlayEl.style.removeProperty('--relative-overlay-height');
      }
      const tableWidth = tableOverlayWidthForModel(model);
      if (tableWidth > 0) {
        overlayEl.style.setProperty('--table-overlay-width', `${tableWidth}px`);
      } else {
        overlayEl.style.removeProperty('--table-overlay-width');
      }
      const simpleTelemetrySize = simpleTelemetryOverlaySizeForModel(model);
      if (simpleTelemetrySize) {
        overlayEl.style.setProperty('--simple-telemetry-overlay-width', `${simpleTelemetrySize.width}px`);
        overlayEl.style.setProperty('--simple-telemetry-overlay-height', `${simpleTelemetrySize.height}px`);
      } else {
        overlayEl.style.removeProperty('--simple-telemetry-overlay-width');
        overlayEl.style.removeProperty('--simple-telemetry-overlay-height');
      }
      overlayEl.classList.toggle('gap-graph-off', model?.overlayId === 'gap-to-leader' && model?.graph?.showGraph === false);
      overlayEl.classList.toggle('gap-trend-off', model?.overlayId === 'gap-to-leader' && model?.graph?.showTrendMetrics === false);
      if (model?.overlayId === 'gap-to-leader') {
        const size = gapPanelSizeForModel(model);
        overlayEl.style.setProperty('--gap-panel-width', `${size.width}px`);
        overlayEl.style.setProperty('--gap-panel-height', `${size.height}px`);
      } else {
        overlayEl.style.removeProperty('--gap-panel-width');
        overlayEl.style.removeProperty('--gap-panel-height');
      }
    }

    function tableOverlayWidthForModel(model) {
      if (model?.bodyKind !== 'table') {
        return null;
      }

      const browserSource = model?.effectiveSettings?.rendered?.browserSource || {};
      const evidenceWidth = Number(browserSource.baseWidth || browserSource.width);
      if (Number.isFinite(evidenceWidth) && evidenceWidth > 0) {
        return Math.round(evidenceWidth);
      }

      if (!Array.isArray(model?.columns)) {
        return null;
      }

      const columnsWidth = model.columns.reduce((total, column) => {
        const width = Number(column?.width || column?.configuredWidth || 0);
        return Number.isFinite(width) && width > 0 ? total + width : total;
      }, 0);
      return columnsWidth > 0 ? columnsWidth + 34 : null;
    }

    function simpleTelemetryOverlaySizeForModel(model) {
      if (model?.overlayId !== 'session-weather' && model?.overlayId !== 'pit-service') {
        return null;
      }

      const browserSource = model?.effectiveSettings?.rendered?.browserSource || {};
      const width = Number(browserSource.baseWidth || browserSource.width);
      const height = Number(browserSource.baseHeight || browserSource.height);
      if (!Number.isFinite(width) || width <= 0 || !Number.isFinite(height) || height <= 0) {
        return null;
      }

      return {
        width: Math.max(1, Math.round(width)),
        height: Math.max(1, Math.round(height))
      };
    }

    function relativeOverlaySizeForModel(model) {
      const browserSource = model?.effectiveSettings?.rendered?.browserSource || {};
      const evidenceWidth = Number(browserSource.baseWidth || browserSource.width);
      const evidenceHeight = Number(browserSource.baseHeight || browserSource.height);
      const height = Number.isFinite(evidenceHeight) && evidenceHeight > 0
        ? Math.max(1, Math.round(evidenceHeight))
        : null;
      if (Number.isFinite(evidenceWidth) && evidenceWidth > 0) {
        return {
          width: Math.max(1, Math.round(evidenceWidth)),
          height: height || 308
        };
      }

      const columns = Array.isArray(model?.columns) ? model.columns : [];
      const tableWidth = columns.reduce((total, column) => {
        const width = Number(column?.width);
        return total + (Number.isFinite(width) && width > 0 ? width : 0);
      }, 0);
      return {
        width: Math.max(1, tableWidth + 34),
        height: height || 308
      };
    }

    function isFuelNonRaceModel(model) {
      if (model?.overlayId !== 'fuel-calculator') {
        return false;
      }

      const titles = Array.isArray(model.metricSections)
        ? model.metricSections.map((section) => String(section?.title || '').trim())
        : [];
      return titles.includes('Fuel Range')
        && !titles.includes('Race Information')
        && !titles.includes('Stint Targets');
    }

    function fuelContentHeightForModel(model) {
      const metricSections = Array.isArray(model?.metricSections)
        ? model.metricSections.filter((section) => Array.isArray(section?.rows) && section.rows.length > 0)
        : [];
      const gridSections = Array.isArray(model?.gridSections)
        ? model.gridSections.filter((section) => Array.isArray(section?.rows) && section.rows.length > 0)
        : [];
      const chartSections = Array.isArray(model?.chartSections)
        ? model.chartSections.filter((section) => Array.isArray(section?.series) && section.series.length > 0)
        : [];
      const metricRowCount = metricSections.reduce((total, section) => total + section.rows.length, 0);
      const gridRowCount = gridSections.reduce((total, section) => total + section.rows.length + 1, 0);
      const rowCount = metricRowCount + gridRowCount;
      const sectionCount = metricSections.length + gridSections.length;
      let height = fuelContentHeight(rowCount, sectionCount, {
        clampToDefault: !isFuelLapsWorkbenchModel(model)
      });
      if (chartSections.length > 0) {
        height += chartSections.reduce((total, section) => total + fuelChartSectionHeight(section), 0)
          + chartSections.length * 10;
        if (rowCount > 0) {
          const chartStackHeight = fuelChartStackHeight(chartSections);
          height = Math.max(
            fuelContentHeight(rowCount, sectionCount, { clampToDefault: !isFuelLapsWorkbenchModel(model) }),
            chartStackHeight);
        }
      }
      const hasHeader = Array.isArray(model?.headerItems)
        && model.headerItems.some((item) => String(item?.value || '').trim());
      if (!hasHeader) {
        height = Math.max(
          metricGeometryNumber('minimumChromeAdjustedHeight', 80),
          height - metricGeometryNumber('headerChromeHeight', 38));
      }

      return isFuelLapsWorkbenchModel(model)
        ? Math.max(height, 540)
        : height;
    }

    function fuelChartSectionHeight(section) {
      const height = Number(section?.height);
      return Number.isFinite(height) && height > 0 ? Math.round(height) : 310;
    }

    function fuelChartStackHeight(sections) {
      return metricGeometryNumber('headerChromeHeight', 38)
        + metricGeometryNumber('fuelContentVerticalPadding', 26)
        + sections.reduce((total, section) => total + fuelChartSectionHeight(section), 0)
        + Math.max(0, sections.length - 1) * 10
        + metricGeometryNumber('collapsedFooterReserveHeight', 8);
    }

    function isFuelLapsWorkbenchModel(model) {
      if (model?.overlayId !== 'fuel-calculator') {
        return false;
      }

      const status = String(model?.status || '').trim().toLowerCase();
      return status === 'laps workbench'
        || status === 'fuel/lap workbench'
        || status === 'fuel/range workbench'
        || status === 'fuel/target usage workbench'
        || status === 'fuel/plan workbench'
        || status === 'fuel/stint targets workbench'
        || status === 'fuel/stint sequence workbench'
        || status === 'fuel/model readiness workbench'
        || status === 'fuel/pit request workbench'
        || status === 'fuel/sector burn workbench';
    }

    function isFuelV2ComparisonModel(model) {
      if (model?.overlayId !== 'fuel-calculator') return false;
      const metricSections = Array.isArray(model?.metricSections) ? model.metricSections : [];
      const hasV2ComparisonColumns = metricSections.some((section) =>
        Array.isArray(section?.rows)
        && section.rows.some((row) => Array.isArray(row?.segments) && row.segments.length >= 7));
      return hasV2ComparisonColumns
        || ['fuel/stint sequence workbench', 'fuel/model readiness workbench']
          .includes(String(model?.status || '').trim().toLowerCase());
    }

    function gapPanelSizeForModel(model) {
      const graph = model?.graph || {};
      if (graph.showGraph === false) return { width: 326, height: 275 };
      if (graph.showTrendMetrics === false) return { width: 410, height: 275 };
      return { width: 620, height: 275 };
    }

    function fuelContentHeight(rowCount, sectionCount, options = {}) {
      const minimumHeight = metricGeometryNumber('minimumFuelCalculatorHeight', 126);
      if (rowCount <= 0 || sectionCount <= 0) return minimumHeight;
      const rowGaps = Math.max(0, rowCount - sectionCount) * metricGeometryNumber('rowGap', 5);
      const sectionGaps = Math.max(0, sectionCount - 1) * metricGeometryNumber('sectionGap', 8);
      const segmentedRowHeight = options?.clampToDefault === false
        ? 43
        : metricGeometryNumber('segmentedRowHeight', 35);
      const height = metricGeometryNumber('headerChromeHeight', 38)
        + metricGeometryNumber('fuelContentVerticalPadding', 26)
        + sectionCount * metricGeometryNumber('fuelSectionTitleReserveHeight', 14)
        + rowCount * segmentedRowHeight
        + rowGaps
        + sectionGaps
        + metricGeometryNumber('collapsedFooterReserveHeight', 8);
      const maximumHeight = numberOr(overlaySizesGeometry?.fuelCalculatorHeight, 315);
      return Math.max(
        minimumHeight,
        options?.clampToDefault === false ? height : Math.min(maximumHeight, height));
    }

    function renderHeaderItems(model, fallbackStatus) {
      const hasHeaderItems = Array.isArray(model?.headerItems);
      const items = hasHeaderItems ? model.headerItems : [];
      const visibleItems = items
        .filter((item) => String(item?.key || '').toLowerCase() !== 'status')
        .map((item) => ({
          key: String(item?.key || '').trim(),
          value: String(item?.value || '').trim(),
          tone: toneClass(item?.tone)
        }))
        .filter((item) => item.value);
      if (statusEl) {
        statusEl.textContent = '';
        statusEl.hidden = true;
      }

      if (headerItemsEl) {
        headerItemsEl.innerHTML = visibleItems.map((item) => {
          const key = item.key.toLowerCase();
          const id = key === 'timeremaining' ? ' id="time-remaining"' : '';
          const className = key === 'timeremaining'
            ? `header-item time-remaining ${item.tone}`
            : `header-item header-item-${cssClassToken(key || 'item')} ${item.tone}`;
          return `<div${id} class="${className}" data-key="${escapeHtml(item.key)}" data-tone="${escapeAttribute(item.tone)}">${escapeHtml(item.value)}</div>`;
        }).join('');
        setHeaderBandVisible(visibleItems.length > 0);
      } else if (timeRemainingEl) {
        const value = visibleItems.find((item) => item.key.toLowerCase() === 'timeremaining')?.value || '';
        timeRemainingEl.textContent = value;
        timeRemainingEl.hidden = !value;
        setHeaderBandVisible(Boolean(value));
      }
    }

    function renderFooterSource(model) {
      if (!sourceEl) return;
      const items = Array.isArray(model?.footerItems) ? model.footerItems : [];
      const text = items.map((item) => String(item?.value || '').trim()).filter(Boolean).join('  |  ');
      sourceEl.textContent = text;
      sourceEl.hidden = !text;
    }

    function clearFooterSource() {
      if (!sourceEl) return;
      sourceEl.hidden = true;
      sourceEl.textContent = '';
    }

    function clearHeaderItems() {
      if (statusEl) {
        statusEl.textContent = '';
        statusEl.hidden = true;
      }
      if (headerItemsEl) {
        headerItemsEl.textContent = '';
      } else if (timeRemainingEl) {
        timeRemainingEl.hidden = true;
        timeRemainingEl.textContent = '';
      }
      setHeaderBandVisible(false);
    }

    function setHeaderBandVisible(hasRenderedItems) {
      const keepStaticHeader = document.body.classList.contains('stream-chat-page');
      const visible = hasRenderedItems || keepStaticHeader;
      if (headerEl) {
        headerEl.hidden = !visible;
      }
      if (overlayEl) {
        overlayEl.classList.toggle('has-header-items', hasRenderedItems);
        overlayEl.classList.toggle('has-header-band', visible);
      }
    }

    function cssClassToken(value) {
      return String(value || '')
        .toLowerCase()
        .replace(/[^a-z0-9_-]+/g, '-')
        .replace(/^-+|-+$/g, '') || 'item';
    }

    function drawOverlayGraph(canvas, model) {
      if (!canvas) return;
      const rect = canvas.getBoundingClientRect();
      const width = Math.max(1, rect.width);
      const height = Math.max(1, rect.height);
      const dpr = window.devicePixelRatio || 1;
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
      const ctx = canvas.getContext('2d');
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx.clearRect(0, 0, width, height);

      if (drawOverlayGapGraph(ctx, width, height, model?.graph)) {
        return;
      }

      const points = Array.isArray(model?.points) ? model.points : [];
      const values = points.map(Number).filter(Number.isFinite);
      if (values.length < 2) {
        drawEmptyGapTrendFrame(ctx, width, height, model?.graph);
        return;
      }

      const { plot, axisWidth } = gapGraphLayout(width, height);
      const max = Math.max(1, ...values.map((value) => Math.max(0, value)));
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.28, 'rgba(140, 174, 212, 0.28)');
      ctx.lineWidth = 1;
      for (let index = 1; index < 4; index += 1) {
        const y = plot.top + index * plot.height / 4;
        ctx.beginPath();
        ctx.moveTo(plot.left, y);
        ctx.lineTo(plot.left + plot.width, y);
        ctx.stroke();
      }
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.24, 'rgba(140, 174, 212, 0.24)');
      ctx.beginPath();
      ctx.moveTo(plot.left, plot.top + plot.height);
      ctx.lineTo(plot.left + plot.width, plot.top + plot.height);
      ctx.stroke();
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.34, 'rgba(140, 174, 212, 0.34)');
      ctx.beginPath();
      ctx.moveTo(plot.left, plot.top);
      ctx.lineTo(plot.left + plot.width, plot.top);
      ctx.stroke();

      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      ctx.font = '10px "Segoe UI", Arial, sans-serif';
      ctx.textBaseline = 'middle';
      ctx.textAlign = 'right';
      ctx.fillText('leader', axisWidth - 8, plot.top + 7);
      ctx.fillText(formatSignedGap(max), axisWidth - 8, plot.top + plot.height - 7);
      ctx.textAlign = 'left';
      ctx.fillText('10m', plot.left, plot.top + plot.height + 12);
      ctx.textAlign = 'right';
      ctx.fillText('now', plot.left + plot.width, plot.top + plot.height + 12);

      ctx.strokeStyle = themeColor('--tmr-cyan', '#00e8ff');
      ctx.lineWidth = 2;
      ctx.lineJoin = 'round';
      ctx.lineCap = 'round';
      ctx.beginPath();
      values.forEach((value, index) => {
        const progress = index / Math.max(1, values.length - 1);
        const normalized = Math.max(0, value) / max;
        const x = plot.left + progress * plot.width;
        const y = plot.top + normalized * plot.height;
        if (index === 0) {
          ctx.moveTo(x, y);
        } else {
          ctx.lineTo(x, y);
        }
      });
      ctx.stroke();
    }

    function drawOverlayGapGraph(ctx, width, height, graph) {
      const series = Array.isArray(graph?.series) ? graph.series : [];
      const metrics = Array.isArray(graph?.trendMetrics) ? graph.trendMetrics : [];
      if (graph?.showGraph === false) {
        if (graph?.showTrendMetrics !== false && metrics.length > 0) {
          drawGapFocusedMetricsTable(ctx, gapMetricOnlyRect(width, height), graph);
        }

        return true;
      }

      const totalSeriesPoints = series.reduce((total, item) => total + (Array.isArray(item?.points) ? item.points.length : 0), 0);
      if (totalSeriesPoints < 2) {
        return false;
      }

      const { plot, labelLane, metricsRect } = gapGraphLayout(width, height, graph);
      const scale = graph.scale || { isFocusRelative: false, maxGapSeconds: graph.maxGapSeconds };
      const maxGapSeconds = Math.max(1, numberOr(scale.maxGapSeconds, graph.maxGapSeconds, 1));
      drawGapWeatherBands(ctx, graph, plot);
      drawGapPitWindows(ctx, graph, plot);
      drawGapLapIntervals(ctx, graph, plot);
      drawGapGrid(ctx, graph, scale, plot, maxGapSeconds);
      drawGapScaleLabels(ctx, graph, scale, plot, maxGapSeconds);
      drawGapLeaderMarkers(ctx, graph, plot);

      const labels = [];
      const orderedSeries = series
        .map((item, sourceIndex) => ({ item, sourceIndex }))
        .sort((a, b) =>
          Number(Boolean(a.item?.isClassLeader)) - Number(Boolean(b.item?.isClassLeader))
          || Number(Boolean(a.item?.isReference)) - Number(Boolean(b.item?.isReference)));
      orderedSeries.forEach(({ item, sourceIndex }) => {
        if (scale?.isFocusRelative === true && item?.isClassLeader) return;

        const color = graphSeriesColor(item, sourceIndex, graph?.threatCarIdx);
        const alpha = clamp01(numberOr(item?.alpha, 1)) * graphSeriesAlphaMultiplier(item, graph?.threatCarIdx);
        const pointsForSeries = (Array.isArray(item?.points) ? item.points : [])
          .filter((point) => Number.isFinite(point?.axisSeconds) && Number.isFinite(point?.gapSeconds))
          .sort((a, b) => a.axisSeconds - b.axisSeconds);
        if (pointsForSeries.length === 0) return;

        ctx.save();
        ctx.globalAlpha = alpha;
        ctx.strokeStyle = color;
        ctx.fillStyle = color;
        ctx.lineWidth = item?.isReference ? 2.6 : item?.isClassLeader ? 1.8 : 1.25;
        ctx.lineJoin = 'round';
        ctx.lineCap = 'round';
        if (item?.isStale || item?.isStickyExit) ctx.setLineDash([6, 4]);
        drawGapSeriesSegments(ctx, graph, scale, plot, maxGapSeconds, pointsForSeries);
        ctx.restore();

        const latest = pointsForSeries[pointsForSeries.length - 1];
        if (!gapPointInScale(scale, maxGapSeconds, latest)) return;
        const latestPoint = gapPoint(graph, scale, plot, maxGapSeconds, latest.axisSeconds, latest.gapSeconds);
        labels.push({
          text: item?.isClassLeader ? 'P1' : Number.isFinite(item?.classPosition) ? `P${item.classPosition}` : `#${item?.carIdx ?? '--'}`,
          point: latestPoint,
          color,
          isReference: Boolean(item?.isReference),
          isClassLeader: Boolean(item?.isClassLeader)
        });
        if (item?.isStale) {
          ctx.save();
          ctx.strokeStyle = color;
          ctx.lineWidth = 1.2;
          ctx.beginPath();
          ctx.moveTo(latestPoint.x - 4, latestPoint.y - 4);
          ctx.lineTo(latestPoint.x + 4, latestPoint.y + 4);
          ctx.moveTo(latestPoint.x - 4, latestPoint.y + 4);
          ctx.lineTo(latestPoint.x + 4, latestPoint.y - 4);
          ctx.stroke();
          ctx.restore();
        }
      });

      drawGapThreatAnnotation(ctx, graph?.activeThreat, plot);
      drawGapEndpointLabels(ctx, labels, plot, labelLane);
      drawGapDriverMarkers(ctx, graph, scale, plot, maxGapSeconds);
      if (metricsRect) drawGapFocusedMetricsTable(ctx, metricsRect, graph);
      return true;
    }

    function gapGraphLayout(width, height, graph = null) {
      const axisWidth = gapGeometryNumber('axisWidth', 58);
      const xAxisHeight = gapGeometryNumber('xAxisHeight', 17);
      const labelLaneWidth = gapGeometryNumber('endpointLabelLaneWidth', 38);
      const metricsWidth = gapMetricsTableWidth(width, graph);
      const plotHeight = Math.max(40, height - xAxisHeight);
      const metricsRect = metricsWidth > 0
        ? { left: width - metricsWidth, top: 0, width: metricsWidth, height: plotHeight }
        : null;
      const chartRight = metricsRect ? metricsRect.left - gapGeometryNumber('metricsTableGap', 10) : width - 4;
      const labelLane = {
        left: chartRight - labelLaneWidth,
        top: 0,
        width: labelLaneWidth,
        height: plotHeight
      };
      const plot = {
        left: axisWidth,
        top: 0,
        width: Math.max(40, labelLane.left - axisWidth),
        height: plotHeight
      };
      return { plot, labelLane, metricsRect, plotHeight, axisWidth };
    }

    function gapMetricOnlyRect(width, height) {
      if (gapGraphGeometry?.metricOnlyUsesFullFrame !== false) {
        return { left: 0, top: 0, width, height };
      }

      const xAxisHeight = gapGeometryNumber('xAxisHeight', 17);
      return { left: 0, top: 0, width, height: Math.max(1, height - xAxisHeight) };
    }

    function drawEmptyGapTrendFrame(ctx, width, height, graph) {
      const { plot, metricsRect } = gapGraphLayout(width, height, graph);
      ctx.save();
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.18, 'rgba(140, 174, 212, 0.18)');
      ctx.lineWidth = 1;
      for (let index = 1; index < 4; index += 1) {
        const y = plot.top + index * plot.height / 4;
        ctx.beginPath();
        ctx.moveTo(plot.left, y);
        ctx.lineTo(plot.left + plot.width, y);
        ctx.stroke();
      }

      ctx.restore();
      if (metricsRect) drawGapFocusedMetricsTable(ctx, metricsRect, graph);
    }

    function drawGapSeriesSegments(ctx, graph, scale, plot, maxGapSeconds, points) {
      let segment = [];
      for (const point of points) {
        const inScale = gapPointInScale(scale, maxGapSeconds, point);
        if ((!inScale || point.startsSegment === true) && segment.length > 0) {
          drawGapSegment(ctx, segment);
          segment = [];
        }
        if (inScale) segment.push(gapPoint(graph, scale, plot, maxGapSeconds, point.axisSeconds, point.gapSeconds));
      }
      drawGapSegment(ctx, segment);
    }

    function gapPointInScale(scale, maximum, point) {
      if (scale?.isFocusRelative !== true) return point.gapSeconds <= maximum;
      const delta = point.gapSeconds - referenceGapAt(scale.referencePoints || [], point.axisSeconds);
      return delta >= -Math.max(1, numberOr(scale.aheadSeconds, 1))
        && delta <= Math.max(1, numberOr(scale.behindSeconds, 1));
    }

    function drawGapSegment(ctx, segment) {
      if (segment.length === 0) return;
      if (segment.length === 1) {
        drawCanvasPoint(ctx, segment[0], 3.5);
        return;
      }
      ctx.beginPath();
      segment.forEach((point, index) => {
        if (index === 0) ctx.moveTo(point.x, point.y);
        else ctx.lineTo(point.x, point.y);
      });
      ctx.stroke();
      drawCanvasPoint(ctx, segment[segment.length - 1], 3.5);
    }

    function drawCanvasPoint(ctx, point, radius) {
      ctx.beginPath();
      ctx.arc(point.x, point.y, radius, 0, Math.PI * 2);
      ctx.fill();
    }

    function drawGapWeatherBands(ctx, graph, plot) {
      const weather = Array.isArray(graph?.weather) ? graph.weather : [];
      if (weather.length === 0) return;
      const domain = graphDomain(graph);
      weather.forEach((point, index) => {
        const color = weatherColor(point?.condition);
        if (!color) return;
        const nextAxis = Number.isFinite(weather[index + 1]?.axisSeconds) ? weather[index + 1].axisSeconds : domain.end;
        const start = Math.max(domain.start, numberOr(point?.axisSeconds, domain.start));
        const end = Math.min(domain.end, nextAxis);
        if (end <= start) return;
        const x = axisToX(graph, plot, start);
        const nextX = axisToX(graph, plot, end);
        ctx.fillStyle = color;
        ctx.fillRect(x, plot.top, Math.max(1, nextX - x), plot.height);
        if (isDeclaredWet(point?.condition)) {
          ctx.fillStyle = 'rgba(94, 190, 255, 0.17)';
          ctx.fillRect(x, plot.top, Math.max(1, nextX - x), 4);
        }
      });
    }

    function drawGapPitWindows(ctx, graph, plot) {
      const windows = Array.isArray(graph?.pitWindows) ? graph.pitWindows : [];
      if (windows.length === 0) return;
      const domain = graphDomain(graph);
      ctx.save();
      for (const window of windows) {
        const start = Math.max(domain.start, numberOr(window?.entryAxisSeconds, domain.start));
        const end = Math.min(domain.end, Number.isFinite(window?.exitAxisSeconds) ? window.exitAxisSeconds : domain.end);
        if (end <= start) continue;
        const x = axisToX(graph, plot, start);
        const nextX = axisToX(graph, plot, end);
        if (nextX <= x) continue;
        ctx.fillStyle = window?.isActive === true
          ? 'rgba(112, 224, 146, 0.19)'
          : 'rgba(112, 224, 146, 0.13)';
        ctx.fillRect(x, plot.top, Math.max(1, nextX - x), plot.height);
        ctx.strokeStyle = window?.isActive === true
          ? 'rgba(112, 224, 146, 0.52)'
          : 'rgba(112, 224, 146, 0.36)';
        ctx.setLineDash([4, 4]);
        ctx.beginPath();
        ctx.moveTo(x, plot.top);
        ctx.lineTo(x, plot.top + plot.height);
        ctx.moveTo(nextX, plot.top);
        ctx.lineTo(nextX, plot.top + plot.height);
        ctx.stroke();
      }
      ctx.restore();
    }

    function drawGapLapIntervals(ctx, graph, plot) {
      const lapSeconds = Number(graph?.lapReferenceSeconds);
      if (!Number.isFinite(lapSeconds) || lapSeconds < 20) return;
      const domain = graphDomain(graph);
      const duration = domain.end - domain.start;
      const interval = lapSeconds * 5;
      if (duration < interval * 0.75) return;
      ctx.save();
      ctx.strokeStyle = 'rgba(255, 255, 255, 0.13)';
      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      ctx.font = '10px "Segoe UI", Arial, sans-serif';
      ctx.textAlign = 'center';
      ctx.textBaseline = 'top';
      for (let elapsed = interval; elapsed < duration; elapsed += interval) {
        const x = plot.left + elapsed / duration * plot.width;
        ctx.beginPath();
        ctx.moveTo(x, plot.top);
        ctx.lineTo(x, plot.top + plot.height);
        ctx.stroke();
        ctx.fillText(`${Math.round(elapsed / lapSeconds)}L`, x, plot.top + plot.height + 1);
      }
      ctx.restore();
    }

    function drawGapGrid(ctx, graph, scale, plot, maxGapSeconds) {
      ctx.save();
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.24, 'rgba(140, 174, 212, 0.24)');
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(plot.left, plot.top);
      ctx.lineTo(plot.left + plot.width, plot.top);
      ctx.moveTo(plot.left, plot.top + plot.height);
      ctx.lineTo(plot.left + plot.width, plot.top + plot.height);
      ctx.stroke();
      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      ctx.font = '10px "Segoe UI", Arial, sans-serif';
      ctx.textAlign = 'right';
      ctx.textBaseline = 'middle';

      if (scale?.isFocusRelative === true) {
        const referenceY = focusReferenceY(plot);
        ctx.strokeStyle = themeRgba('--tmr-green-rgb', 0.43, 'rgba(112, 224, 146, 0.43)');
        ctx.beginPath();
        ctx.moveTo(plot.left, referenceY);
        ctx.lineTo(plot.left + plot.width, referenceY);
        ctx.stroke();
        ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.18, 'rgba(140, 174, 212, 0.18)');
        ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');

        const aheadStep = niceGridStep(numberOr(scale.aheadSeconds, 1) / 2);
        for (let value = aheadStep; value < numberOr(scale.aheadSeconds, 0); value += aheadStep) {
          const y = gapDeltaToY(-value, scale, plot);
          drawGridLineWithLabel(ctx, plot, y, formatDeltaSeconds(-value));
        }
        const behindStep = niceGridStep(numberOr(scale.behindSeconds, 1) / 2);
        for (let value = behindStep; value < numberOr(scale.behindSeconds, 0); value += behindStep) {
          const y = gapDeltaToY(value, scale, plot);
          drawGridLineWithLabel(ctx, plot, y, formatDeltaSeconds(value));
        }
        ctx.restore();
        return;
      }

      const labelYs = [plot.top + 7, plot.top + plot.height - 7];
      const step = niceGridStep(maxGapSeconds / 4);
      for (let value = step; value < maxGapSeconds; value += step) {
        drawGridLineWithLabel(ctx, plot, gapToY(value, maxGapSeconds, plot), formatSignedGap(value), labelYs);
      }
      const lapSeconds = Number(graph?.lapReferenceSeconds);
      if (Number.isFinite(lapSeconds) && lapSeconds >= 20 && maxGapSeconds >= lapSeconds * 0.85) {
        ctx.strokeStyle = 'rgba(255, 255, 255, 0.58)';
        ctx.fillStyle = themeColor('--tmr-text', '#ffffff');
        for (let lap = 1; lap * lapSeconds < maxGapSeconds; lap += 1) {
          drawGridLineWithLabel(ctx, plot, gapToY(lap * lapSeconds, maxGapSeconds, plot), `+${lap} lap`, labelYs);
        }
      }
      ctx.restore();
    }

    function drawGridLineWithLabel(ctx, plot, y, label, labelYs = null) {
      ctx.beginPath();
      ctx.moveTo(plot.left, y);
      ctx.lineTo(plot.left + plot.width, y);
      ctx.stroke();
      if (Array.isArray(labelYs) && labelYs.some((usedY) => Math.abs(usedY - y) < 13)) {
        return;
      }
      ctx.fillText(label, plot.left - 8, y);
      if (Array.isArray(labelYs)) {
        labelYs.push(y);
      }
    }

    function drawGapScaleLabels(ctx, graph, scale, plot, maxGapSeconds) {
      ctx.save();
      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      ctx.font = '10px "Segoe UI", Arial, sans-serif';
      ctx.textBaseline = 'middle';
      ctx.textAlign = 'right';
      if (scale?.isFocusRelative === true) {
        ctx.fillText('ahead', plot.left - 8, plot.top + 7);
        ctx.fillText(formatDeltaSeconds(-numberOr(scale.aheadSeconds, 0)), plot.left - 8, plot.top + 18);
        ctx.fillText(formatDeltaSeconds(numberOr(scale.behindSeconds, 0)), plot.left - 8, plot.top + plot.height - 8);
      } else {
        ctx.fillText('leader', plot.left - 8, plot.top + 7);
        ctx.fillText(formatSignedGap(maxGapSeconds), plot.left - 8, plot.top + plot.height - 7);
      }
      ctx.textAlign = 'left';
      ctx.textBaseline = 'alphabetic';
      ctx.fillText(formatTrendWindow(graphDomain(graph).end - graphDomain(graph).start), plot.left, plot.top + plot.height + 13);
      ctx.textAlign = 'right';
      ctx.fillText('now', plot.left + plot.width, plot.top + plot.height + 13);
      ctx.restore();
    }

    function drawGapLeaderMarkers(ctx, graph, plot) {
      const markers = Array.isArray(graph?.leaderChanges) ? graph.leaderChanges : [];
      if (markers.length === 0) return;
      ctx.save();
      ctx.strokeStyle = 'rgba(255, 255, 255, 0.45)';
      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
      ctx.setLineDash([2, 4]);
      for (const marker of markers) {
        if (!Number.isFinite(marker?.axisSeconds)) continue;
        const x = axisToX(graph, plot, marker.axisSeconds);
        ctx.beginPath();
        ctx.moveTo(x, plot.top);
        ctx.lineTo(x, plot.top + plot.height);
        ctx.stroke();
        ctx.fillText('leader', x + 4, plot.top + 12);
      }
      ctx.restore();
    }

    function drawGapDriverMarkers(ctx, graph, scale, plot, maxGapSeconds) {
      const markers = Array.isArray(graph?.driverChanges) ? graph.driverChanges : [];
      if (markers.length === 0) return;
      ctx.save();
      ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
      for (const marker of markers) {
        if (!Number.isFinite(marker?.axisSeconds) || !Number.isFinite(marker?.gapSeconds)) continue;
        if (gapDriverMarkerIsReferenceSwitch(marker)) continue;
        const point = gapPoint(graph, scale, plot, maxGapSeconds, marker.axisSeconds, marker.gapSeconds);
        const color = marker.isReference ? themeColor('--tmr-green', '#70e092') : themeColor('--tmr-text-secondary', '#cdd8e4');
        ctx.strokeStyle = color;
        ctx.fillStyle = themeColor('--tmr-surface', '#121e2a');
        ctx.lineWidth = marker.isReference ? 1.8 : 1.3;
        ctx.beginPath();
        ctx.moveTo(point.x, point.y - 9);
        ctx.lineTo(point.x, point.y + 9);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(point.x, point.y, 4.5, 0, Math.PI * 2);
        ctx.fill();
        ctx.stroke();
        const label = gapDriverMarkerDisplayLabel(marker);
        if (label) {
          ctx.fillStyle = color;
          ctx.fillText(label.slice(0, 3), point.x + 6, point.y - 8);
        }
      }
      ctx.restore();
    }

    function gapDriverMarkerDisplayLabel(marker) {
      const label = String(marker?.label || '').trim();
      return gapDriverMarkerIsReferenceSwitch(marker) ? '' : label || 'DR';
    }

    function gapDriverMarkerIsReferenceSwitch(marker) {
      const label = String(marker?.label || '').trim();
      return Boolean(marker?.isReference) && label.toUpperCase() === 'REF';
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

    function drawGapThreatAnnotation(ctx, metric, plot) {
      const chaser = metric?.chaser;
      if (!chaser) return;
      const metricLabel = String(metric?.label || '').trim();
      const suffix = metricLabel && metricLabel.toLowerCase() !== 'threat' ? ` ${metricLabel}` : '';
      const text = `Threat ${chaser.label || `#${chaser.carIdx ?? '--'}`} ${formatFocusedTrendChangeSeconds(-chaser.gainSeconds)}${suffix}`;
      ctx.save();
      ctx.font = '700 8.5px "Segoe UI", Arial, sans-serif';
      const textWidth = ctx.measureText(text).width;
      const badgeHeight = 16;
      const x = Math.min(Math.max(plot.left + 2, plot.left + plot.width / 2 - textWidth / 2), plot.left + plot.width - textWidth - 8);
      const y = plot.top + plot.height - badgeHeight - 6;
      ctx.lineWidth = 1;
      drawRoundedRect(
        ctx,
        x - 4,
        y - 1,
        textWidth + 8,
        badgeHeight,
        3,
        'rgba(18, 24, 28, 0.84)',
        colorWithAlpha(themeColor('--tmr-error', '#ec7063'), 0.38));
      ctx.fillStyle = themeColor('--tmr-error', '#ec7063');
      ctx.textBaseline = 'middle';
      ctx.fillText(text, x, y + badgeHeight / 2 - 0.5);
      ctx.restore();
    }

    function drawGapFocusedMetricsTable(ctx, rect, graph) {
      const metrics = Array.isArray(graph?.trendMetrics) && graph.trendMetrics.length > 0
        ? graph.trendMetrics
        : [];
      const visibleMetrics = metrics.filter(Boolean);
      const layout = gapMetricTableLayout(rect, visibleMetrics.length);
      ctx.save();
      ctx.lineWidth = 1;
      drawRoundedRect(
        ctx,
        rect.left,
        rect.top,
        rect.width,
        rect.height,
        3,
        'rgba(9, 14, 18, 0.82)',
        themeRgba('--tmr-cyan-rgb', 0.22, 'rgba(0, 232, 255, 0.22)'));

      ctx.textBaseline = 'middle';
      ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
      ctx.fillStyle = themeColor('--tmr-text', '#f7fbff');
      ctx.textAlign = 'left';
      ctx.fillText('Signals', layout.contentLeft, rect.top + 11);
      ctx.font = '8px "Segoe UI", Arial, sans-serif';
      ctx.fillStyle = themeColor('--tmr-text-muted', '#8caed4');
      drawGapMetricText(ctx, 'Metric', gapMetricColumnBounds(rect, rect.top + 25, 12).label, 'left');
      ctx.textAlign = 'right';
      drawGapMetricText(ctx, graph?.comparisonLabel || '--', gapMetricColumnBounds(rect, rect.top + 25, 12).value, 'right');
      drawGapMetricText(ctx, 'Threat', gapMetricColumnBounds(rect, rect.top + 25, 12).threat, 'right');
      ctx.strokeStyle = themeRgba('--tmr-text-muted-rgb', 0.18, 'rgba(140, 174, 212, 0.18)');
      ctx.beginPath();
      ctx.moveTo(layout.contentLeft, rect.top + 40);
      ctx.lineTo(layout.contentRight, rect.top + 40);
      ctx.stroke();

      ctx.font = `${layout.rowHeight < 16 ? '8px' : '9px'} "Segoe UI", Arial, sans-serif`;
      visibleMetrics.forEach((metric, index) => {
        const y = layout.rowsTop + index * layout.rowHeight;
        const valueColor = gapMetricValueColor(metric, numberOr(graph?.metricDeadbandSeconds, 0.25));
        const chaserColor = gapMetricChaserColor(metric);
        const rowTextHeight = Math.max(10, Math.min(14, layout.rowHeight));
        const textTop = y - rowTextHeight / 2;
        const columns = gapMetricColumnBounds(rect, textTop, rowTextHeight);
        if (layout.rowHeight >= 12) {
          const fill = index % 2 === 0 ? 'rgba(255, 255, 255, 0.075)' : 'rgba(255, 255, 255, 0.035)';
          [columns.label, columns.value, columns.threat].forEach((cell) => {
            drawRoundedRect(
              ctx,
              cell.left,
              y - layout.rowHeight / 2 + 1,
              Math.max(1, cell.width),
              Math.max(9, layout.rowHeight - 2),
              2,
              fill,
              'rgba(140, 174, 212, 0.08)');
          });
        }
        ctx.fillStyle = themeColor('--tmr-text-secondary', '#cdd8e4');
        drawGapMetricText(ctx, metric?.label || '--', columns.label, 'left');
        ctx.fillStyle = valueColor;
        drawGapMetricText(ctx, gapMetricValueText(metric), columns.value, 'right');
        ctx.fillStyle = chaserColor;
        drawGapMetricText(ctx, gapMetricChaserText(metric), columns.threat, 'right');
      });
      ctx.restore();
    }

    function gapMetricTableLayout(rect, metricCount) {
      const inset = gapGeometryNumber('metricsTableInset', 10);
      const rowsTop = rect.top + gapGeometryNumber('metricsRowsTopOffset', 48);
      const availableHeight = Math.max(1, rect.top + rect.height - gapGeometryNumber('metricsBottomPadding', 8) - rowsTop);
      return {
        contentLeft: rect.left + inset,
        contentRight: rect.left + rect.width - inset,
        rowsTop,
        rowHeight: Math.max(
          gapGeometryNumber('metricsRowMinHeight', 12),
          Math.min(gapGeometryNumber('metricsRowMaxHeight', 26), availableHeight / Math.max(1, metricCount)))
      };
    }

    function gapMetricColumnBounds(rect, y, height) {
      const inset = gapGeometryNumber('metricsTableInset', 10);
      const gap = gapGeometryNumber('metricsColumnGap', 6);
      const contentLeft = rect.left + inset;
      const contentWidth = Math.max(1, rect.width - inset * 2);
      const labelWidth = Math.max(48, Math.min(56, contentWidth * 0.25));
      const valueWidth = Math.max(64, Math.min(76, contentWidth * 0.32));
      const threatWidth = Math.max(1, contentWidth - labelWidth - valueWidth - gap * 2);
      const valueLeft = contentLeft + labelWidth + gap;
      const threatLeft = valueLeft + valueWidth + gap;
      return {
        label: { left: contentLeft, top: y, width: labelWidth, height },
        value: { left: valueLeft, top: y, width: valueWidth, height },
        threat: { left: threatLeft, top: y, width: threatWidth, height }
      };
    }

    function gapGeometryNumber(key, fallback) {
      return numberOr(gapGraphGeometry?.[key], fallback);
    }

    function metricGeometryNumber(key, fallback) {
      return numberOr(metricRowsGeometry?.[key], fallback);
    }

    function drawGapMetricText(ctx, text, bounds, align) {
      ctx.save();
      ctx.beginPath();
      ctx.rect(bounds.left, bounds.top, Math.max(1, bounds.width), Math.max(1, bounds.height));
      ctx.clip();
      ctx.textAlign = align;
      const padding = Math.min(5, Math.max(3, bounds.width * 0.08));
      const x = align === 'right'
        ? bounds.left + bounds.width - padding
        : align === 'center'
          ? bounds.left + bounds.width / 2
          : bounds.left + padding;
      ctx.fillText(String(text || ''), x, bounds.top + bounds.height / 2);
      ctx.restore();
    }

    function gapMetricValueText(metric) {
      const state = String(metric?.state || '').toLowerCase();
      if (state === 'pit') return gapPitSecondsText(metric?.comparisonPit);
      if (state === 'pitlap') return gapPitLapText(metric?.comparisonPit);
      if (state === 'tire') return gapTireText(metric?.comparisonTire);
      if (state === 'stint') return metric?.comparisonText || '--';
      if (state === 'last' || state === 'status') return metric?.comparisonText || '--';
      if (state === 'ready' && Number.isFinite(metric?.focusGapChangeSeconds)) return formatFocusedTrendChangeSeconds(-metric.focusGapChangeSeconds);
      if (state === 'ready' && metric?.stateLabel) return metric.stateLabel;
      if (state === 'warming') return metric?.stateLabel || '--';
      if (state === 'leaderchanged') return 'leader';
      return '--';
    }

    function gapMetricValueColor(metric, deadbandSeconds) {
      const state = String(metric?.state || '').toLowerCase();
      if (state === 'pit') return gapPitSecondsComparisonColor(metric?.primaryPit, metric?.comparisonPit);
      if (state === 'pitlap') return gapPitLapComparisonColor(metric?.primaryPit, metric?.comparisonPit);
      if (state === 'tire') return gapTireComparisonColor(metric?.primaryTire, metric?.comparisonTire);
      if (state === 'last') return gapLastLapComparisonColor(metric?.primaryText, metric?.comparisonText);
      if (state === 'status' || state === 'stint') return gapNeutralMetricColor(metric?.comparisonText);
      const value = Number(metric?.focusGapChangeSeconds);
      if (state !== 'ready' || !Number.isFinite(value)) {
        return state === 'warming' || state === 'leaderchanged'
          ? themeColor('--tmr-text-muted', '#8caed4')
          : 'rgba(140, 174, 212, 0.72)';
      }
      if (Math.abs(value) < deadbandSeconds) return 'rgba(205, 218, 228, 0.88)';
      return value > 0 ? themeColor('--tmr-error', '#ec7063') : themeColor('--tmr-green', '#70e092');
    }

    function gapMetricChaserText(metric) {
      const state = String(metric?.state || '').toLowerCase();
      if (state === 'pit') return gapPitSecondsText(metric?.threatPit);
      if (state === 'pitlap') return gapPitLapText(metric?.threatPit);
      if (state === 'tire') return gapTireText(metric?.threatTire);
      if (state === 'stint') return metric?.threatText || '--';
      if (state === 'last' || state === 'status') return metric?.threatText || '--';
      if (state === 'ready' && metric?.chaser) {
        return `${metric.chaser.label || `#${metric.chaser.carIdx ?? '--'}`} ${formatFocusedTrendChangeSeconds(-metric.chaser.gainSeconds)}`;
      }
      if (state === 'leaderchanged') return 'reset';
      return '--';
    }

    function gapMetricChaserColor(metric) {
      const state = String(metric?.state || '').toLowerCase();
      if (state === 'pit') return gapPitSecondsComparisonColor(metric?.primaryPit, metric?.threatPit);
      if (state === 'pitlap') return gapPitLapComparisonColor(metric?.primaryPit, metric?.threatPit);
      if (state === 'tire') return gapTireComparisonColor(metric?.primaryTire, metric?.threatTire);
      if (state === 'last') return gapLastLapComparisonColor(metric?.primaryText, metric?.threatText);
      if (state === 'status' || state === 'stint') return gapNeutralMetricColor(metric?.threatText);
      return state === 'ready' && metric?.chaser
        ? themeColor('--tmr-error', '#ec7063')
        : 'rgba(140, 174, 212, 0.72)';
    }

    function gapPitSecondsText(pit) {
      const seconds = Number(pit?.seconds);
      if (!Number.isFinite(seconds)) return '--';
      return seconds >= 60
        ? `${Math.floor(seconds / 60)}:${Math.round(seconds % 60).toString().padStart(2, '0')}`
        : `${Math.round(seconds)}s`;
    }

    function gapPitLapText(pit) {
      const lap = Number(pit?.lap);
      return Number.isFinite(lap) && lap > 0 ? `L${lap}` : '--';
    }

    function gapPitSecondsComparisonColor(focusPit, comparisonPit) {
      const comparisonSeconds = Number(comparisonPit?.seconds);
      if (!Number.isFinite(comparisonSeconds)) return 'rgba(140, 174, 212, 0.72)';

      const focusSeconds = Number(focusPit?.seconds);
      if (!Number.isFinite(focusSeconds)) return 'rgba(205, 218, 228, 0.88)';

      const delta = focusSeconds - comparisonSeconds;
      if (Math.abs(delta) <= 1) return 'rgba(205, 218, 228, 0.88)';
      return delta < 0 ? themeColor('--tmr-green', '#70e092') : themeColor('--tmr-error', '#ec7063');
    }

    function gapPitLapComparisonColor(focusPit, comparisonPit) {
      const comparisonLap = Number(comparisonPit?.lap);
      if (!Number.isFinite(comparisonLap) || comparisonLap <= 0) return 'rgba(140, 174, 212, 0.72)';

      const focusLap = Number(focusPit?.lap);
      if (!Number.isFinite(focusLap) || focusLap <= 0 || focusLap === comparisonLap) {
        return 'rgba(205, 218, 228, 0.88)';
      }

      return focusLap < comparisonLap ? themeColor('--tmr-green', '#70e092') : themeColor('--tmr-error', '#ec7063');
    }

    function gapTireText(tire) {
      const text = String(tire?.shortLabel || tire?.label || '').trim();
      return text || '--';
    }

    function gapTireComparisonColor(focusTire, comparisonTire) {
      const comparison = String(comparisonTire?.shortLabel || comparisonTire?.label || '').trim().toLowerCase();
      if (!comparison) return 'rgba(140, 174, 212, 0.72)';

      const focus = String(focusTire?.shortLabel || focusTire?.label || '').trim().toLowerCase();
      if (!focus || focus === comparison) {
        return comparisonTire?.isWet === true
          ? themeColor('--tmr-cyan', '#00e8ff')
          : 'rgba(205, 218, 228, 0.88)';
      }

      return comparisonTire?.isWet === true
        ? themeColor('--tmr-cyan', '#00e8ff')
        : themeColor('--tmr-amber', '#ffcc66');
    }

    function gapLastLapComparisonColor(focusText, comparisonText) {
      const focus = lapTimeTextToSeconds(focusText);
      const comparison = lapTimeTextToSeconds(comparisonText);
      if (!Number.isFinite(comparison)) return 'rgba(140, 174, 212, 0.72)';
      if (!Number.isFinite(focus)) return 'rgba(205, 218, 228, 0.88)';
      const delta = comparison - focus;
      if (Math.abs(delta) <= 0.05) return 'rgba(205, 218, 228, 0.88)';
      return delta < 0 ? themeColor('--tmr-error', '#ec7063') : themeColor('--tmr-green', '#70e092');
    }

    function gapNeutralMetricColor(value) {
      const comparison = String(value || '').trim();
      if (!comparison || comparison === '--') return 'rgba(140, 174, 212, 0.72)';
      return 'rgba(205, 218, 228, 0.88)';
    }

    function lapTimeTextToSeconds(value) {
      const text = String(value || '').trim();
      if (!text || text === '--') return NaN;
      const match = /^(\d+):(\d+(?:\.\d+)?)$/.exec(text);
      if (match) {
        return Number(match[1]) * 60 + Number(match[2]);
      }

      const seconds = Number(text);
      return Number.isFinite(seconds) ? seconds : NaN;
    }

    function drawGapEndpointLabels(ctx, labels, plot, labelLane) {
      if (!labels.length) return;
      const labelHeight = 13;
      const pinned = labels.filter((label) => shouldPinGapEndpointLabel(label, plot));
      const floating = labels.filter((label) => !shouldPinGapEndpointLabel(label, plot));
      floating
        .sort((a, b) => gapEndpointLabelPriority(a) - gapEndpointLabelPriority(b) || a.point.y - b.point.y)
        .forEach((label) => {
          const y = clampGapEndpointLabelY(label.point.y - labelHeight / 2, plot, labelHeight);
          drawGapEndpointLabel(ctx, label, y, plot, plot, false);
        });

      const bounds = labelLane || plot;
      const ordered = pinned
        .map((label) => ({ ...label, y: clampGapEndpointLabelY(label.point.y - labelHeight / 2, bounds, labelHeight) }))
        .sort((a, b) => a.y - b.y || gapEndpointLabelPriority(a) - gapEndpointLabelPriority(b));
      if (ordered.length === 0) return;
      const minY = bounds.top + 1;
      const maxY = bounds.top + bounds.height - labelHeight - 1;
      for (let index = 0; index < ordered.length; index += 1) {
        ordered[index].y = Math.max(minY, Math.min(maxY, ordered[index].y));
        if (index > 0) {
          ordered[index].y = Math.max(ordered[index].y, ordered[index - 1].y + labelHeight + 1);
        }
      }
      if (ordered[ordered.length - 1].y > maxY) {
        const shift = ordered[ordered.length - 1].y - maxY;
        ordered.forEach((label) => { label.y = Math.max(minY, label.y - shift); });
      }

      ordered
        .sort((a, b) => gapEndpointLabelPriority(a) - gapEndpointLabelPriority(b))
        .forEach((label) => drawGapEndpointLabel(ctx, label, label.y, plot, bounds, true));
    }

    function drawGapEndpointLabel(ctx, label, y, plot, labelBounds, pinnedToLane) {
      const labelHeight = 13;
      ctx.save();
      ctx.font = `${label.isReference ? '700 10px' : '700 9px'} "Segoe UI", Arial, sans-serif`;
      ctx.textBaseline = 'middle';
      const textWidth = ctx.measureText(label.text).width;
      const x = pinnedToLane
        ? Math.min(labelBounds.left + labelBounds.width - textWidth - 1, Math.max(labelBounds.left + 4, label.point.x + 8))
        : Math.min(labelBounds.left + labelBounds.width - textWidth - 2, label.point.x + 6);
      if (pinnedToLane || Math.abs(y + labelHeight / 2 - label.point.y) > 3) {
        ctx.strokeStyle = colorWithAlpha(label.color, 0.32);
        ctx.beginPath();
        ctx.moveTo(label.point.x + 3, label.point.y);
        ctx.lineTo(x - 2, y + labelHeight / 2);
        ctx.stroke();
      }
      ctx.fillStyle = label.isReference ? 'rgba(18, 30, 42, 0.74)' : 'rgba(18, 30, 42, 0.59)';
      ctx.fillRect(x - 2, y, textWidth + 4, labelHeight);
      ctx.fillStyle = colorWithAlpha(label.color, label.isReference ? 1 : 0.78);
      ctx.fillText(label.text, x, y + labelHeight / 2);
      ctx.restore();
    }

    function shouldPinGapEndpointLabel(label, plot) {
      return label.point.x >= plot.left + plot.width - 4;
    }

    function clampGapEndpointLabelY(y, bounds, labelHeight) {
      return Math.max(bounds.top + 1, Math.min(bounds.top + bounds.height - labelHeight - 1, y));
    }

    function gapEndpointLabelPriority(label) {
      if (label.isReference) return 2;
      return label.isClassLeader ? 1 : 0;
    }

    function graphSeriesColor(series, index, threatCarIdx) {
      if (Number.isFinite(threatCarIdx) && series?.carIdx === threatCarIdx) return themeColor('--tmr-error', '#ec7063');
      if (series?.isReference) return themeColor('--tmr-cyan', '#00e8ff');
      if (series?.isClassLeader) return themeColor('--tmr-text', '#ffffff');
      const colors = [
        themeColor('--tmr-amber', '#ffd15b'),
        themeColor('--tmr-green', '#70e092'),
        themeColor('--tmr-magenta', '#ff62d2')
      ];
      return colors[index % colors.length];
    }

    function graphSeriesAlphaMultiplier(series, threatCarIdx) {
      return series?.isClassLeader || series?.isReference || (Number.isFinite(threatCarIdx) && series?.carIdx === threatCarIdx) ? 1 : 0.48;
    }

    function gapPoint(graph, scale, plot, maxGapSeconds, axisSeconds, gapSeconds) {
      const x = axisToX(graph, plot, axisSeconds);
      const y = scale?.isFocusRelative === true
        ? gapDeltaToY(gapSeconds - referenceGapAt(scale.referencePoints || [], axisSeconds), scale, plot)
        : gapToY(gapSeconds, maxGapSeconds, plot);
      return { x, y };
    }

    function axisToX(graph, plot, axisSeconds) {
      const domain = graphDomain(graph);
      const ratio = (axisSeconds - domain.start) / Math.max(1, domain.end - domain.start);
      return plot.left + Math.max(0, Math.min(1, ratio)) * plot.width;
    }

    function gapToY(gapSeconds, maxGapSeconds, plot) {
      return plot.top + Math.max(0, Math.min(1, gapSeconds / Math.max(1, maxGapSeconds))) * plot.height;
    }

    function gapDeltaToY(deltaSeconds, scale, plot) {
      const referenceY = focusReferenceY(plot);
      if (deltaSeconds < 0) {
        const ratio = Math.max(0, Math.min(1, Math.abs(deltaSeconds) / Math.max(1, numberOr(scale?.aheadSeconds, 1))));
        return referenceY - ratio * Math.max(1, referenceY - (plot.top + 18));
      }
      const ratio = Math.max(0, Math.min(1, deltaSeconds / Math.max(1, numberOr(scale?.behindSeconds, 1))));
      return referenceY + ratio * Math.max(1, plot.top + plot.height - 8 - referenceY);
    }

    function focusReferenceY(plot) {
      return plot.top + plot.height * 0.56;
    }

    function referenceGapAt(points, axisSeconds) {
      const ordered = (Array.isArray(points) ? points : [])
        .filter((point) => Number.isFinite(point?.axisSeconds) && Number.isFinite(point?.gapSeconds))
        .sort((a, b) => a.axisSeconds - b.axisSeconds);
      if (ordered.length === 0) return 0;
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

    function weatherColor(condition) {
      if (condition === 2 || String(condition).toLowerCase() === 'damp') return 'rgba(75, 170, 205, 0.08)';
      if (condition === 3 || String(condition).toLowerCase() === 'wet') return 'rgba(70, 135, 230, 0.13)';
      if (isDeclaredWet(condition)) return 'rgba(78, 142, 238, 0.17)';
      return null;
    }

    function isDeclaredWet(condition) {
      return condition === 4 || String(condition).toLowerCase() === 'declaredwet' || String(condition).toLowerCase() === 'declared-wet';
    }

    function niceGridStep(value) {
      if (!Number.isFinite(value) || value <= 0.25) return 0.25;
      const magnitude = Math.pow(10, Math.floor(Math.log10(value)));
      const normalized = value / magnitude;
      for (const step of [1, 2, 2.5, 5, 10]) {
        if (normalized <= step) return step * magnitude;
      }
      return 10 * magnitude;
    }

    function formatDeltaSeconds(value) {
      if (!Number.isFinite(value)) return '--';
      const sign = value > 0 ? '+' : value < 0 ? '-' : '';
      const absolute = Math.abs(value);
      if (absolute >= 60) {
        const minutes = Math.floor(absolute / 60);
        return `${sign}${minutes}:${(absolute % 60).toFixed(1).padStart(4, '0')}`;
      }
      return `${sign}${absolute.toFixed(1)}s`;
    }

    function formatChangeSeconds(value) {
      if (!Number.isFinite(value)) return '--';
      if (Math.abs(value) < 0.05) return '0.0';
      return `${value > 0 ? '+' : ''}${value.toFixed(1)}`;
    }

    function formatFocusedTrendChangeSeconds(value) {
      return formatChangeSeconds(value);
    }

    function formatTrendWindow(seconds) {
      if (!Number.isFinite(seconds) || seconds <= 0) return '--';
      return seconds >= 3600 ? `${(seconds / 3600).toFixed(seconds >= 36000 ? 0 : 1)}h` : `${Math.round(seconds / 60)}m`;
    }

    function numberOr(...values) {
      for (const value of values) {
        const number = Number(value);
        if (Number.isFinite(number)) return number;
      }
      return 0;
    }

    function clamp01(value) {
      return Math.max(0, Math.min(1, Number.isFinite(value) ? value : 0));
    }

    function colorWithAlpha(color, alpha) {
      const parsed = parseHexColor(color);
      if (parsed) return `rgba(${parsed.r}, ${parsed.g}, ${parsed.b}, ${alpha})`;
      return color;
    }

    function formatSignedGap(value) {
      if (!Number.isFinite(value)) return '--';
      if (Math.abs(value) >= 60) {
        const minutes = Math.floor(Math.abs(value) / 60);
        const seconds = Math.abs(value) - minutes * 60;
        return `+${minutes}:${seconds.toFixed(1).padStart(4, '0')}`;
      }
      return `+${value.toFixed(1)}s`;
    }

    function displayModelHeaders(model) {
      return (Array.isArray(model?.columns) ? model.columns : []).map((column, index) => ({
        label: column.label,
        dataKey: column.dataKey,
        width: column.width,
        align: column.alignment,
        value: (row) => escapeHtml((row?.cells || [])[index] || '')
      }));
    }

    function bar(label, value, color) {
      const percent = Number.isFinite(value) ? Math.max(0, Math.min(1, value)) * 100 : 0;
      return `
        <div class="bar-row">
          <div class="muted">${escapeHtml(label)}</div>
          <div class="bar"><span style="width:${percent.toFixed(0)}%; background:${color};"></span></div>
          <div>${formatPercent(Number.isFinite(value) ? value : null)}</div>
        </div>`;
    }

    {{MODULE_SCRIPT}}

    function render() {
      const module = browserOverlay.module;
      if (!module?.render) {
        contentEl.innerHTML = '<div class="empty">Unknown overlay route.</div>';
        clearHeaderItems();
        clearFooterSource();
        return;
      }

      module.render();
    }

    async function refresh() {
      const module = browserOverlay.module;
      try {
        if (module?.beforeRefresh) {
          await module.beforeRefresh();
        }

        const start = pitWallPanelBatch?.captureDiagnostics ? performance.now() : null;
        render();
        if (pitWallEmbedded) {
          fitPitWallPanel();
          if (pitWallPanelBatch) publishPitWallPanelState(pitWallPanelBatch.model, null,
            start === null ? null : performance.now() - start);
        }
      } catch (error) {
        if (pitWallEmbedded) publishPitWallPanelState(null, error);
        postBrowserSourceEvent('model-error', null, error);
        if (module?.renderOffline) {
          module.renderOffline(error);
          return;
        }

        clearHeaderItems();
        clearFooterSource();
        contentEl.innerHTML = `<div class="empty">${escapeHtml(error.message)}</div>`;
      }
    }

    const module = browserOverlay.module;
    postBrowserSourceEvent('page-loaded');
    if (pitWallEmbedded) {
      async function refreshWorkspacePanel() {
        await refresh();
        setTimeout(refreshWorkspacePanel, Math.max(100, page.refreshIntervalMilliseconds || 250));
      }
      refreshWorkspacePanel();
    } else if (module?.start) {
      module.start({ refresh });
    } else {
      refresh();
      setInterval(refresh, page.refreshIntervalMilliseconds || 250);
    }
