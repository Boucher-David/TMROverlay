function createPitWallLayout(toolbar, board, catalogue, dimensions, onChange) {
  const storageKey = 'tmr.pit-wall.layout.v1';
  const panels = new Map(catalogue.panels.map(panel => [panel.id, panel]));
  const builtIn = new Map([...board.querySelectorAll('[data-workspace-panel]')].map(card => [card.dataset.workspacePanel, card]));
  const cards = new Map(builtIn);
  const presetNames = { timing: 'Timing', 'race-analysis': 'Race analysis', 'track-maps': 'Track maps',
    'competitor-strategy': 'Competitor strategy', empty: 'Blank' };
  const profiles = new Map();
  let layoutId = 'timing';
  let layout = presetLayout(layoutId);
  let editing = false;
  let draggedId = null;
  let panelModels = {};
  let batch = {};
  window.TmrPitWallModel = id => ({
    model: cards.has(id) ? panelModels[id] ?? null : null,
    generatedAtUtc: batch.generatedAtUtc,
    captureDiagnostics: batch.captureDiagnostics === true
  });

  restore();
  const requestedLayout = new URLSearchParams(window.location.search).get('layout');
  if (Object.hasOwn(catalogue.layouts, requestedLayout)) {
    layoutId = requestedLayout;
    layout = presetLayout(layoutId);
  }

  toolbar.innerHTML = `
    <label>Layout <select data-layout-choice aria-label="Layout"></select></label>
    <button type="button" data-layout-edit aria-pressed="false">Edit layout</button>
    <div class="pit-wall-layout-edit" data-layout-editor hidden>
      <label>Panel <select data-panel-choice aria-label="Panel"></select></label>
      <button type="button" data-panel-add>Add panel</button>
      <label>Layout name <input type="text" aria-label="Layout name" maxlength="48"></label>
      <button type="button" data-layout-save>Save layout</button>
    </div>
    <span class="pit-wall-layout-message" role="status" data-layout-message></span>`;

  const choice = toolbar.querySelector('[data-layout-choice]');
  const panelChoice = toolbar.querySelector('[data-panel-choice]');
  const addButton = toolbar.querySelector('[data-panel-add]');
  const editButton = toolbar.querySelector('[data-layout-edit]');
  const editor = toolbar.querySelector('[data-layout-editor]');
  const nameInput = toolbar.querySelector('input');
  const message = toolbar.querySelector('[data-layout-message]');
  const saveButton = toolbar.querySelector('[data-layout-save]');
  toolbar.hidden = false;
  nameInput.value = profiles.get(layoutId)?.name || '';

  board.style.setProperty('--pit-wall-workspace-columns', dimensions.workspaceColumns);
  board.style.setProperty('--pit-wall-workspace-row', `${dimensions.workspaceRowHeight}px`);
  const sizeLimits = { minRows: dimensions.workspaceMinimumRows, maxRows: dimensions.workspaceMaximumRows };

  choice.addEventListener('change', () => {
    layoutId = choice.value;
    layout = profiles.has(layoutId) ? copyLayout(profiles.get(layoutId).panels) : presetLayout(layoutId);
    nameInput.value = profiles.get(layoutId)?.name || '';
    commit();
  });
  editButton.addEventListener('click', () => {
    editing = !editing;
    editor.hidden = !editing;
    editButton.textContent = editing ? 'Done' : 'Edit layout';
    editButton.setAttribute('aria-pressed', String(editing));
    message.textContent = '';
    render();
    onChange();
  });
  addButton.addEventListener('click', () => {
    const panel = panels.get(panelChoice.value);
    if (!panel || layout.some(item => item.id === panel.id)) return;
    layout.push(defaultSize(panel.id));
    commit();
    message.textContent = `${panel.title} added`;
  });
  saveButton.addEventListener('click', () => {
    const name = nameInput.value.trim();
    if (!name) {
      message.textContent = 'Enter a layout name.';
      nameInput.focus();
      return;
    }
    layoutId = `saved:${name}`;
    profiles.set(layoutId, { name, panels: copyLayout(layout) });
    if (profiles.size > 24) {
      const firstSaved = profiles.keys().next().value;
      profiles.delete(firstSaved);
    }
    commit();
    message.textContent = `Saved ${name}`;
  });

  board.addEventListener('dragover', event => {
    if (editing && draggedId && event.target.closest('[data-workspace-panel]')) {
      event.preventDefault();
      event.dataTransfer.dropEffect = 'move';
    }
  });
  board.addEventListener('drop', event => {
    const target = event.target.closest('[data-workspace-panel]')?.dataset.workspacePanel;
    if (!editing || !draggedId || !target) return;
    event.preventDefault();
    movePanel(draggedId, layout.findIndex(item => item.id === target));
    draggedId = null;
  });
  window.addEventListener('message', event => {
    if (event.origin !== window.location.origin || event.data?.type !== 'tmr-pit-wall-panel') return;
    const card = cards.get(event.data.panel);
    const frame = card?.querySelector('iframe');
    if (!frame || frame.contentWindow !== event.source) return;
    const visible = event.data.visible === true;
    const placeholder = card.querySelector('[data-panel-status]');
    card.dataset.overlayVisible = String(visible);
    placeholder.hidden = visible;
    const status = String(event.data.status || 'Waiting for telemetry').replace(/^hidden \|\s*/i, '');
    if (placeholder.textContent !== status) placeholder.textContent = status;
    if (event.data.diagnostics) recordPitWallPanelDiagnostics(event.data.panel, event.data.diagnostics);
  });
  render();

  return {
    isCustom: () => board.dataset.workspaceLayout === 'true',
    panelIds: () => layout.filter(item => panels.get(item.id).overlayId).map(item => item.id),
    panels() {
      return layout.map(item => {
        const card = cards.get(item.id);
        return { id: item.id, width: card?.offsetWidth ?? 0, height: card?.offsetHeight ?? 0,
          visible: Boolean(card && !card.hidden && !board.hidden) };
      });
    },
    updateModels(payload) {
      batch = payload || {};
      panelModels = batch.panels || {};
      board.dataset.panelsReady = String(layout.every(item => !panels.get(item.id).overlayId || item.id in panelModels));
    }
  };

  function defaultSize(id) {
    const panel = panels.get(id);
    return { id, columns: panel.columns, rows: panel.rows };
  }

  function copyLayout(items) {
    return items.map(item => ({ ...item }));
  }

  function presetLayout(id) {
    return (catalogue.layouts[id] || catalogue.layouts.timing).map(defaultSize);
  }

  function sanitizeLayout(items) {
    if (!Array.isArray(items)) return null;
    const seen = new Set();
    return items.filter(item => {
      if (!panels.has(item?.id) || seen.has(item.id)) return false;
      seen.add(item.id);
      return true;
    }).map(item => {
      const base = defaultSize(item.id);
      return {
        id: item.id,
        columns: bounded(item.columns, 3, dimensions.workspaceColumns, base.columns),
        rows: bounded(item.rows, dimensions.workspaceMinimumRows, dimensions.workspaceMaximumRows, base.rows)
      };
    });
  }

  function restore() {
    try {
      const state = JSON.parse(localStorage.getItem(storageKey));
      if (state?.version !== catalogue.version) return;
      for (const profile of (Array.isArray(state.profiles) ? state.profiles : []).slice(0, 24)) {
        const name = typeof profile?.name === 'string' ? profile.name.trim().slice(0, 48) : '';
        const saved = sanitizeLayout(profile?.panels);
        if (name && saved) profiles.set(`saved:${name}`, { name, panels: saved });
      }
      if (profiles.has(state.layoutId) || Object.hasOwn(catalogue.layouts, state.layoutId)) {
        layoutId = state.layoutId;
        layout = sanitizeLayout(state.layout) || presetLayout(layoutId);
      }
    } catch {
      // The workspace remains usable with an ephemeral layout when storage is unavailable.
    }
  }

  function commit() {
    if (profiles.has(layoutId)) profiles.get(layoutId).panels = copyLayout(layout);
    try {
      localStorage.setItem(storageKey, JSON.stringify({
        version: catalogue.version, layoutId, layout, profiles: [...profiles.values()]
      }));
    } catch {
      message.textContent = 'This browser could not save the layout.';
    }
    render();
    onChange();
  }

  function render() {
    const standardTiming = layoutId === 'timing'
      && JSON.stringify(layout) === JSON.stringify(presetLayout('timing'));
    board.dataset.workspaceLayout = String(editing || !standardTiming);
    board.dataset.workspaceEditing = String(editing);
    const selected = new Set(layout.map(item => item.id));
    for (const [id, card] of cards) {
      if (selected.has(id)) continue;
      if (builtIn.has(id)) {
        card.hidden = true;
      } else {
        card.remove();
        cards.delete(id);
      }
    }

    layout.forEach((item, index) => {
      const panel = panels.get(item.id);
      let card = cards.get(item.id);
      if (!card) {
        card = createOverlayCard(panel);
        cards.set(item.id, card);
        board.append(card);
      }
      card.hidden = false;
      card.style.order = index;
      applySize(card, item);
      let controls = card.querySelector('[data-panel-controls]');
      if (editing && !controls) {
        controls = addControls(card, panel);
      }
      if (controls) controls.hidden = !editing;
    });

    const choices = [...Object.entries(presetNames), ...[...profiles].map(([id, profile]) => [id, profile.name])];
    setOptions(choice, choices, layoutId);
    setOptions(panelChoice, [...panels.values()].filter(panel => !selected.has(panel.id)).map(panel => [panel.id, panel.title]));
    addButton.disabled = panelChoice.options.length === 0;
  }

  function setOptions(select, options, selected = select.value) {
    select.replaceChildren(...options.map(([id, label]) => new Option(label, id)));
    if (options.some(([id]) => id === selected)) select.value = selected;
  }

  function createOverlayCard(panel) {
    const card = document.createElement('section');
    card.className = 'pit-wall-panel pit-wall-analysis-panel';
    card.dataset.workspacePanel = panel.id;
    card.dataset.overlayVisible = 'false';
    const heading = document.createElement('div');
    heading.className = 'pit-wall-panel-heading';
    const title = document.createElement('h2');
    title.textContent = panel.title;
    heading.append(title);
    if (panel.context) {
      const context = document.createElement('span');
      context.textContent = panel.context;
      heading.append(context);
    }

    const body = document.createElement('div');
    body.className = 'pit-wall-analysis-content';
    const placeholder = document.createElement('p');
    placeholder.className = 'pit-wall-placeholder';
    placeholder.dataset.panelStatus = '';
    placeholder.textContent = 'Waiting for telemetry';
    const frame = document.createElement('iframe');
    frame.title = panel.title;
    const url = new URL(`/overlays/${panel.overlayId}`, window.location.origin);
    const current = new URLSearchParams(window.location.search);
    for (const key of ['preview', 'frame']) {
      if (current.has(key)) url.searchParams.set(key, current.get(key));
    }
    if (current.get('fixture') === 'production-model-replay') url.searchParams.set('fixture', current.get('fixture'));
    url.searchParams.set('pitWallPanel', panel.id);
    frame.src = url.pathname + url.search;
    body.append(frame, placeholder);
    card.append(heading, body);
    return card;
  }

  function addControls(card, panel) {
    const controls = document.createElement('div');
    controls.className = 'pit-wall-panel-layout-controls';
    controls.dataset.panelControls = '';
    const move = button('Move', `Move ${panel.title}`);
    move.draggable = true;
    move.addEventListener('dragstart', event => {
      draggedId = panel.id;
      event.dataTransfer.setData('text/plain', panel.id);
      event.dataTransfer.effectAllowed = 'move';
    });
    move.addEventListener('dragend', () => { draggedId = null; });
    move.addEventListener('keydown', event => {
      if (!['ArrowUp', 'ArrowLeft', 'ArrowDown', 'ArrowRight'].includes(event.key)) return;
      event.preventDefault();
      const direction = ['ArrowUp', 'ArrowLeft'].includes(event.key) ? -1 : 1;
      movePanel(panel.id, layout.findIndex(item => item.id === panel.id) + direction);
    });
    move.title = 'Drag, or use arrow keys to move';
    const resize = button('Resize', `Resize ${panel.title}`);
    resize.className = 'pit-wall-resize-handle';
    resize.title = 'Drag, or use arrow keys to resize';
    resize.addEventListener('pointerdown', event => startResize(event, resize, card, panel.id));
    resize.addEventListener('keydown', event => {
      const adjustments = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
      if (!adjustments[event.key]) return;
      event.preventDefault();
      const item = layout.find(item => item.id === panel.id);
      const [columns, rows] = adjustments[event.key];
      setSize(item, item.columns + columns, item.rows + rows);
      commit();
    });
    const remove = button('Remove', `Remove ${panel.title}`);
    remove.addEventListener('click', () => {
      layout = layout.filter(item => item.id !== panel.id);
      commit();
      addButton.focus();
    });
    controls.append(move, resize, remove);
    card.prepend(controls);
    return controls;
  }

  function button(label, accessibleName) {
    const element = document.createElement('button');
    element.type = 'button';
    element.textContent = label;
    element.setAttribute('aria-label', accessibleName);
    return element;
  }

  function movePanel(id, target) {
    const index = layout.findIndex(item => item.id === id);
    if (index < 0 || target < 0 || target >= layout.length || index === target) return;
    const [item] = layout.splice(index, 1);
    layout.splice(target, 0, item);
    commit();
    message.textContent = `${panels.get(id).title} moved`;
  }

  function applySize(card, item) {
    card.style.setProperty('--panel-columns', item.columns);
    card.style.setProperty('--panel-rows', item.rows);
  }

  function startResize(event, handle, card, id) {
    if (event.button !== 0) return;
    event.preventDefault();
    const item = layout.find(item => item.id === id);
    const before = { ...item };
    const columnSize = (board.clientWidth + dimensions.panelGap) / dimensions.workspaceColumns;
    const rowSize = dimensions.workspaceRowHeight + dimensions.panelGap;
    handle.setPointerCapture(event.pointerId);
    const move = next => {
      setSize(item,
        before.columns + Math.round((next.clientX - event.clientX) / columnSize),
        before.rows + Math.round((next.clientY - event.clientY) / rowSize));
      applySize(card, item);
    };
    const finish = end => {
      handle.removeEventListener('pointermove', move);
      handle.removeEventListener('pointerup', finish);
      handle.removeEventListener('pointercancel', finish);
      if (end.type === 'pointercancel') Object.assign(item, before);
      commit();
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', finish);
    handle.addEventListener('pointercancel', finish);
  }

  function setSize(item, columns, rows) {
    item.columns = bounded(columns, 3, dimensions.workspaceColumns, item.columns);
    item.rows = bounded(rows, sizeLimits.minRows, sizeLimits.maxRows, item.rows);
  }

  function bounded(value, min, max, fallback) {
    return Number.isInteger(value) ? Math.min(max, Math.max(min, value)) : fallback;
  }
}
