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
          select { font: inherit; }
        </style>
        <header><h1>TmrOverlay live telemetry</h1><output id="status" aria-live="polite">Connecting…</output></header>
        <main>
          <section><h2>Raw iRacing frame</h2><pre id="raw"></pre></section>
          <section><h2>Interpreted telemetry</h2><pre id="live"></pre></section>
          <section><h2>Overlay display model</h2><label for="overlays">Overlay</label><select id="overlays"></select><pre id="model"></pre></section>
          <section><h2>Diagnostics</h2><pre id="performance"></pre><pre id="diagnostics"></pre></section>
        </main>
        <script>
          const token = location.hash.slice(1);
          const status = document.querySelector('#status');
          const overlays = document.querySelector('#overlays');
          const fields = { char: ['getUint8', 1], bool: ['getUint8', 1], int: ['getInt32', 4], bitfield: ['getUint32', 4], float: ['getFloat32', 4], double: ['getFloat64', 8] };
          let current = {};
          function show(id, value) {
            document.querySelector(`#${id}`).textContent = typeof value === 'string' ? value : JSON.stringify(value, null, 2);
          }
          function performanceSummary(performance) {
            const cpu = performance?.process?.cpu;
            const lines = [cpu
              ? `TmrOverlay CPU  ${cpu.percentOfOneLogicalProcessor.toFixed(1)}% of one logical processor over ${cpu.sampleWindowSeconds.toFixed(1)} s`
              : 'Sampling TmrOverlay CPU…'];
            const vr = performance?.overlayUpdates?.find(metric => metric.id === 'overlay.flags.steamvr.cpu.percent_of_one_processor');
            if (vr?.last != null) lines.push(`SteamVR worker  ${vr.last.toFixed(1)}% of one logical processor (last sample)`);
            const lan = performance?.metrics?.find(metric => metric.id === 'lan_debug.snapshot');
            if (lan) lines.push(`LAN feed build  ${lan.p95Milliseconds.toFixed(2)} ms p95 over recent snapshots`);
            return lines.join('\n');
          }
          function decodeRaw(raw) {
            if (!raw?.frame) return 'Waiting for a complete raw frame.';
            const { payload, ...frame } = raw.frame;
            const buffer = new DataView(Uint8Array.from(atob(payload), character => character.charCodeAt(0)).buffer);
            const values = {};
            for (const field of raw.schema) {
              const format = fields[field.typeName.toLowerCase()];
              if (!format) continue;
              const [read, width] = format;
              if (field.offset < 0 || field.offset + field.count * width > buffer.byteLength) continue;
              const data = Array.from({ length: field.count }, (_, i) => buffer[read](field.offset + i * width, true));
              values[field.name] = data.length === 1 ? data[0] : data;
            }
            return { captureId: raw.captureId, ...frame, values };
          }
          overlays.addEventListener('change', () => show('model', current.overlayModels?.[overlays.value] ?? {}));
          async function poll() {
            if (!token) { status.textContent = 'Open the full URL copied from Windows Settings.'; return; }
            try {
              const response = await fetch('/api/live', { headers: { Authorization: `Bearer ${token}` } });
              if (response.status === 401) { status.textContent = 'This link has expired. Copy the current URL from Windows Settings.'; return; }
              if (!response.ok) throw new Error(`HTTP ${response.status}`);
              current = await response.json();
              status.textContent = current.live.isConnected ? 'Receiving iRacing telemetry' : 'Connected to Windows · waiting for iRacing';
              show('raw', decodeRaw(current.raw));
              show('live', current.live.latestSample ?? current.live);
              show('performance', performanceSummary(current.diagnostics?.performance));
              show('diagnostics', current.diagnostics);
              const keys = Object.keys(current.overlayModels);
              if (keys.join('|') !== Array.from(overlays.options, option => option.value).join('|')) {
                const selected = overlays.value;
                overlays.replaceChildren(...keys.map(key => new Option(current.overlayModels[key].model.title, key)));
                if (keys.includes(selected)) overlays.value = selected;
              }
              show('model', current.overlayModels[overlays.value] ?? {});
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
