namespace TmrOverlay.App.Diagnostics.Lan;

internal static class LanTelemetryPage
{
    public const string Html = """
        <!doctype html>
        <html lang="en">
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>TmrOverlay live telemetry</title>
        <style>
          :root { color-scheme: dark; font: 16px system-ui; background: #10131d; color: #eef1fa; }
          body { max-width: 1120px; margin: auto; padding: 24px; }
          header { display: flex; align-items: baseline; justify-content: space-between; gap: 16px; flex-wrap: wrap; }
          h1, h2 { margin: 0; }
          h2 { font-size: 1rem; }
          #status { color: #a6dfe9; }
          main { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr)); gap: 16px; margin-top: 20px; }
          section { min-width: 0; border: 1px solid #353b52; background: #191e2b; border-radius: 12px; padding: 16px; }
          pre { white-space: pre-wrap; overflow-wrap: anywhere; overflow: auto; max-height: 400px; font: 0.85rem/1.5 ui-monospace, monospace; margin-bottom: 0; }
          label { display: block; margin-top: 12px; }
          select, button { font: inherit; }
          #crop img:not([hidden]) { display: block; max-width: 100%; margin-top: 8px; }
        </style>
        <header><h1>TmrOverlay live telemetry</h1><output id="status" aria-live="polite">Connecting…</output></header>
        <main>
          <section><h2>Raw iRacing frame</h2><pre id="raw"></pre></section>
          <section><h2>Interpreted telemetry</h2><pre id="live"></pre></section>
          <section><h2>Overlay display model</h2><label for="overlays">Overlay</label><select id="overlays"></select><pre id="model"></pre></section>
          <section><h2>Diagnostics</h2><pre id="performance"></pre><pre id="diagnostics"></pre></section>
          <section id="crop" hidden>
            <h2>Windows overlay crop</h2>
            <p><button id="load-crop" type="button">Load latest crop</button></p>
            <output id="crop-status" aria-live="polite"></output>
            <img id="crop-image" alt="Latest Windows crop of the selected overlay" hidden>
          </section>
        </main>
        <script>
          const token = location.hash.slice(1);
          const status = document.querySelector('#status');
          const overlays = document.querySelector('#overlays');
          const crop = document.querySelector('#crop');
          const cropStatus = document.querySelector('#crop-status');
          const cropImage = document.querySelector('#crop-image');
          const fields = { char: ['getUint8', 1], bool: ['getUint8', 1], int: ['getInt32', 4], bitfield: ['getUint32', 4], float: ['getFloat32', 4], double: ['getFloat64', 8] };
          let current = {};
          let displayedModels = {};
          function show(id, value) {
            document.querySelector(`#${id}`).textContent = typeof value === 'string' ? value : JSON.stringify(value, null, 2);
          }
          function performanceSummary(performance, workspaces) {
            const cpu = performance?.process?.cpu;
            const lines = [cpu
              ? `TmrOverlay CPU  ${cpu.percentOfOneLogicalProcessor.toFixed(1)}% of one logical processor over ${cpu.sampleWindowSeconds.toFixed(1)} s`
              : 'Sampling TmrOverlay CPU…'];
            const vr = performance?.overlayUpdates?.find(metric => metric.id === 'overlay.flags.steamvr.cpu.percent_of_one_processor');
            if (vr?.last != null) lines.push(`SteamVR worker  ${vr.last.toFixed(1)}% of one logical processor (last sample)`);
            const lan = performance?.metrics?.find(metric => metric.id === 'lan_debug.snapshot');
            if (lan) lines.push(`LAN feed build  ${lan.p95Milliseconds.toFixed(2)} ms p95 over recent snapshots`);
            const report = workspaces?.find(workspace => workspace.report)?.report;
            if (report) {
              const describe = timing => timing?.count
                ? `${(timing.totalMilliseconds / timing.count).toFixed(2)} ms mean · ${timing.maximumMilliseconds.toFixed(2)} ms max · ${timing.count} samples`
                : 'Waiting for samples';
              lines.push(`Pit Wall render  ${describe(report.workspaceRender)}`);
              lines.push(`Pit Wall model fetch  ${describe(report.modelFetch)}`);
              if (report.longTasks) lines.push(`Browser long tasks  ${report.longTasks.count}`);
              for (const panel of report.panels) {
                if (panel.render?.count || panel.errorCount) {
                  lines.push(`${panel.panelId}  ${describe(panel.render)}${panel.errorCount ? ` · ${panel.errorCount} errors (${panel.lastError})` : ''}`);
                }
              }
            }
            return lines.join('\n');
          }
          function decodeRaw(raw) {
            if (!raw?.frame) return 'Waiting for a complete raw frame.';
            const { payload, ...frame } = raw.frame;
            const buffer = new DataView(Uint8Array.from(atob(payload), character => character.charCodeAt(0)).buffer);
            const values = {};
            for (const field of raw.schema) {
              const type = field.typeName.toLowerCase().replace(/^ir/, '');
              const format = fields[type];
              if (!format) continue;
              const [read, width] = format;
              if (field.offset < 0 || field.offset + field.count * width > buffer.byteLength) continue;
              const data = Array.from({ length: field.count }, (_, i) => {
                const value = buffer[read](field.offset + i * width, true);
                return type === 'bool' ? value !== 0 : value;
              });
              values[field.name] = data.length === 1 ? data[0] : data;
            }
            return { captureId: raw.captureId, ...frame, values };
          }
          let cropRequest = 0;
          function clearCrop() {
            cropRequest++;
            if (cropImage.src) URL.revokeObjectURL(cropImage.src);
            cropImage.removeAttribute('src');
            cropImage.hidden = true;
            cropStatus.textContent = '';
          }
          overlays.addEventListener('change', () => {
            show('model', displayedModels[overlays.value] ?? {});
            clearCrop();
          });
          document.querySelector('#load-crop').addEventListener('click', async () => {
            clearCrop();
            const request = cropRequest;
            const id = overlays.value;
            const window = current.diagnostics?.windows?.overlays?.find(item => item.overlayId === id);
            if (!window?.screenshotPath) {
              cropStatus.textContent = 'Waiting for a Windows crop of this overlay.';
              return;
            }
            try {
              const response = await fetch(`/api/windows/${encodeURIComponent(id)}`, { headers: { Authorization: `Bearer ${token}` } });
              if (!response.ok) throw new Error();
              const blob = await response.blob();
              if (request !== cropRequest || id !== overlays.value) return;
              cropImage.src = URL.createObjectURL(blob);
              cropImage.hidden = false;
              const kind = window.screenshotSource === 'screen' ? 'Desktop crop' : 'Form-render fallback';
              const time = new Date(window.screenshotCapturedAtUtc).toLocaleTimeString();
              cropStatus.textContent = `${kind} · ${time}${window.screenshotRepresentsCurrentState ? '' : ' · previous window state'}`;
            } catch {
              if (request === cropRequest) cropStatus.textContent = 'Could not load the Windows crop. Try again after the next capture.';
            }
          });
          async function poll() {
            if (!token) { status.textContent = 'Open the full debug link copied from Pit Wall Setup.'; return; }
            try {
              const response = await fetch('/api/live', { headers: { Authorization: `Bearer ${token}` } });
              if (response.status === 401) { status.textContent = 'This link has expired. Copy the current debug link from Pit Wall Setup.'; return; }
              if (!response.ok) {
                status.textContent = `Windows responded with HTTP ${response.status}. Retrying…`;
                setTimeout(poll, 1000);
                return;
              }
              current = await response.json();
              crop.hidden = !current.diagnostics?.windows?.captureScreenshotsEnabled;
              const preview = current.live.sourceId?.startsWith('session-preview-');
              const rawTick = current.raw?.frame?.sessionTick;
              const interpretedTick = current.live.latestSample?.sessionTick;
              const state = preview ? 'Settings preview · synthetic interpreted telemetry'
                : current.live.isConnected ? 'Receiving iRacing telemetry' : 'Connected to Windows · waiting for iRacing';
              const ticks = [];
              if (rawTick != null) ticks.push(`raw tick ${rawTick}`);
              if (interpretedTick != null) ticks.push(`interpreted tick ${interpretedTick}`);
              status.textContent = [state, ...ticks].join(' · ');
              show('raw', decodeRaw(current.raw));
              show('live', current.live.latestSample ?? current.live);
              const workspaces = current.pitWallWorkspaces || [];
              show('performance', performanceSummary(current.diagnostics?.performance, workspaces));
              show('diagnostics', {
                ...current.diagnostics,
                pitWall: workspaces.map(({ clientId, served, report, reportReceivedAtUtc }) => ({
                  clientId, generatedAtUtc: served.generatedAtUtc, telemetrySequence: served.telemetrySequence,
                  sessionTick: served.sessionTick, panelErrors: served.panelErrors, report, reportReceivedAtUtc
                }))
              });
              displayedModels = { ...current.overlayModels };
              for (const { clientId, served } of workspaces) {
                const matches = { ...served.panels, 'pit-wall': served.workspaceModel };
                for (const [panelId, model] of Object.entries(matches)) {
                  displayedModels[`pit-wall/${clientId}/${panelId}`] = {
                    label: `Pit Wall · ${panelId} (${clientId})`, model, generatedAtUtc: served.generatedAtUtc,
                    telemetrySequence: served.telemetrySequence, sessionTick: served.sessionTick
                  };
                }
              }
              const keys = Object.keys(displayedModels);
              if (keys.join('|') !== Array.from(overlays.options, option => option.value).join('|')) {
                const selected = overlays.value;
                overlays.replaceChildren(...keys.map(key => new Option(displayedModels[key].label || displayedModels[key].model.title, key)));
                if (keys.includes(selected)) overlays.value = selected;
                if (overlays.value !== selected) clearCrop();
              }
              show('model', displayedModels[overlays.value] ?? {});
            } catch {
              status.textContent = 'Waiting for the Windows link to reconnect…';
            }
            setTimeout(poll, 1000);
          }
          poll();
        </script>
        </html>
        """;
}
