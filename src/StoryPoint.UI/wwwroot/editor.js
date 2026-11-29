// Browser-only parts of the editor: pointer and keyboard events, drag and drop support, and text editing surfaces.
// All geometry and all document logic live in C#.

// ---- text editing surfaces (the one on the canvas and the fields of dialogs) ----

const surfaces = '.sp-text-editor, .sp-rich';

// Visits text and line breaks of a paragraph in order. A final <br> only keeps an empty line visible.
function walk(block, visit) {
    let last = block;
    while (last.lastChild) last = last.lastChild;
    const visitNode = node => {
        if (node.nodeType === Node.TEXT_NODE) visit(node, node.data);
        else if (node.nodeName === 'BR') { if (node !== last) visit(node, '\n'); }
        else node.childNodes.forEach(visitNode);
    };
    visitNode(block);
}

function blocks(text) {
    return [...text.childNodes].filter(n => n.nodeType === Node.ELEMENT_NODE || (n.nodeType === Node.TEXT_NODE && n.data.length));
}

function position(list, node, offset) {
    const index = list.findIndex(b => b === node || b.contains(node));
    if (index < 0) return null;
    const range = document.createRange();
    range.setStart(node, offset);
    let count = 0;
    walk(list[index], (child, value) => {
        if (child === node) count += child.nodeType === Node.TEXT_NODE ? offset : 0;
        else if (range.comparePoint(child, 0) < 0) count += value.length;
    });
    return { paragraph: index, offset: count };
}

function selectedRange(text) {
    const selection = document.getSelection();
    if (!selection.rangeCount || !text.contains(selection.anchorNode) || !text.contains(selection.focusNode)) return null;
    const range = selection.getRangeAt(0);
    const list = blocks(text);
    if (!list.length) return null;
    const length = block => {
        let count = 0;
        walk(block, (_, value) => { count += value.length; });
        return count;
    };
    // A selection of the whole surface starts and ends on the surface itself.
    const resolve = (node, offset) => {
        if (node !== text) return position(list, node, offset);
        if (offset >= text.childNodes.length) return { paragraph: list.length - 1, offset: length(list[list.length - 1]) };
        return { paragraph: Math.max(list.indexOf(text.childNodes[offset]), 0), offset: 0 };
    };
    const start = resolve(range.startContainer, range.startOffset);
    const end = resolve(range.endContainer, range.endOffset);
    if (!start || !end) return null;
    return { startParagraph: start.paragraph, startOffset: start.offset, endParagraph: end.paragraph, endOffset: end.offset };
}

// The paragraphs of a surface, each run tagged with the element it came from, and the selected range.
export function readElement(text) {
    if (!text) return null;
    const paragraphs = blocks(text).map(block => {
        const runs = [];
        walk(block, (node, value) => {
            const parent = node.nodeType === Node.ELEMENT_NODE ? node : node.parentElement;
            const span = parent && parent.closest('[data-r]');
            runs.push({ text: value, source: span && text.contains(span) ? span.dataset.r : null });
        });
        const source = block.dataset && block.dataset.p !== undefined ? Number(block.dataset.p) : null;
        return { source, runs };
    });
    return { paragraphs, range: selectedRange(text) ?? text.lastRange ?? null };
}

function point(list, paragraph, offset) {
    const block = list[Math.min(paragraph, list.length - 1)];
    let result = null;
    let count = 0;
    walk(block, (node, value) => {
        if (!result && node.nodeType === Node.TEXT_NODE && offset <= count + value.length) result = [node, offset - count];
        count += value.length;
    });
    return result ?? [block, block.childNodes.length];
}

// Focuses a surface and selects a range of it, or all of it.
export function focusElement(text, range) {
    if (!text) return;
    text.focus({ preventScroll: true });
    const list = blocks(text);
    if (!list.length) return;
    const selection = document.getSelection();
    const dom = document.createRange();
    if (range) {
        dom.setStart(...point(list, range.startParagraph, range.startOffset));
        dom.setEnd(...point(list, range.endParagraph, range.endOffset));
    } else {
        dom.selectNodeContents(text);
    }
    selection.removeAllRanges();
    selection.addRange(dom);
    text.lastRange = range;
}

// ---- files ----

// Hands the user a file made on the server.
export async function download(name, stream) {
    const type = name.endsWith('.pptx') ? 'application/vnd.openxmlformats-officedocument.presentationml.presentation' : 'application/pdf';
    const url = URL.createObjectURL(new Blob([await stream.arrayBuffer()], { type }));
    const link = document.createElement('a');
    link.href = url;
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
}

// Keeps the newest message of the chat in sight.
export function scrollToEnd(element) {
    if (element) element.scrollTop = element.scrollHeight;
}

// ---- the editor ----

export function attach(root, dotnet) {
    const queue = [];
    let busy = false;
    let dragging = false;
    // The surface and the mapping from screen to its coordinates are fixed for the whole gesture, even if the page
    // moves or is drawn again meanwhile.
    let frozen = null;
    let surface = null;
    let leaving = false;
    let lastDown = { time: 0, x: 0, y: 0 };
    let dirty = false;

    // Events are delivered one at a time and in order; consecutive moves are merged.
    async function send(name, data) {
        const last = queue[queue.length - 1];
        if (name === 'OnPointerMove' && last && last[0] === name) last[1] = data;
        else queue.push([name, data]);
        if (busy) return;
        busy = true;
        try {
            while (queue.length) {
                const [method, argument] = queue.shift();
                await (argument === undefined ? dotnet.invokeMethodAsync(method) : dotnet.invokeMethodAsync(method, argument));
            }
        } finally {
            busy = false;
        }
    }

    const canvas = () => root.querySelector('svg.sp-canvas');
    const editor = () => root.querySelector('.sp-text-editor');
    const readText = () => readElement(editor());

    // The drawing under the pointer: a page of the page view, or the slide of the canvas (also from around it).
    function surfaceOf(target) {
        return target.closest('svg.sp-surface') ?? (target.closest('.sp-stage') ? canvas() : null);
    }

    function pointer(event) {
        const svg = surface;
        const matrix = frozen ?? svg.getScreenCTM();
        const at = new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse());
        const chain = [];
        for (let node = event.target; node && node !== svg && node !== root; node = node.parentNode)
            if (node.dataset && node.dataset.id) chain.push(node.dataset.id);
        const handle = event.target.closest ? event.target.closest('[data-handle]') : null;
        return {
            x: at.x, y: at.y,
            topId: chain.length ? chain[chain.length - 1] : null,
            deepId: chain.length ? chain[0] : null,
            handle: handle ? handle.dataset.handle : null,
            shift: event.shiftKey, ctrl: event.ctrlKey || event.metaKey, alt: event.altKey,
            scale: Math.hypot(matrix.a, matrix.b)
        };
    }

    function onPointerDown(event) {
        const stage = event.target.closest('.sp-stage');
        const drawing = surfaceOf(event.target);
        if (event.button !== 0 || !drawing || event.target.closest('.sp-text-editor')) return;
        // Scrollbars of the stage are not part of the drawing.
        if (event.target === stage && (event.offsetX >= stage.clientWidth || event.offsetY >= stage.clientHeight)) return;
        event.preventDefault();
        if (document.activeElement instanceof HTMLElement && !editor()) document.activeElement.blur();
        surface = drawing;
        frozen = null;
        const data = pointer(event);
        if (editor()) {
            send('OnLeaveText', readText());
            document.activeElement.blur();
        }
        const now = performance.now();
        const double = now - lastDown.time < 400 && Math.hypot(event.clientX - lastDown.x, event.clientY - lastDown.y) < 5;
        lastDown = { time: double ? 0 : now, x: event.clientX, y: event.clientY };
        if (double) {
            send('OnDoubleClick', data);
            return;
        }
        dragging = true;
        frozen = drawing.getScreenCTM();
        send('OnPointerDown', data);
    }

    function onPointerMove(event) {
        if (dragging) send('OnPointerMove', pointer(event));
    }

    function onPointerUp(event) {
        if (!dragging) return;
        dragging = false;
        send('OnPointerUp', pointer(event));
        frozen = null;
    }

    const formatKeys = new Set(['b', 'i', 'u']);
    const shortcuts = new Set(['z', 'y', 'a', 'c', 'x', 'v', 'd', 'g', 's']);
    const plainKeys = new Set(['Delete', 'Backspace', 'ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Escape']);
    const presentationKeys = new Set([...plainKeys, 'PageUp', 'PageDown', 'Home', 'End', 'Enter', ' ', 'f']);
    presentationKeys.delete('Delete');

    // Called by C#. A browser may refuse full screen; the presentation then stays in the window.
    async function fullscreen(on) {
        try {
            if (on && !document.fullscreenElement) await document.documentElement.requestFullscreen();
            else if (!on && document.fullscreenElement) {
                leaving = true;
                await document.exitFullscreen();
            }
        } catch {
            leaving = false;
        }
    }

    function onFullscreenChange() {
        if (document.fullscreenElement) return;
        if (!leaving) send('OnFullscreenLeft');
        leaving = false;
    }

    function onKeyDown(event) {
        const ctrl = event.ctrlKey || event.metaKey;
        const key = event.key.length === 1 ? event.key.toLowerCase() : event.key;
        const target = event.target.closest ? event.target : null;
        // In the chat, Enter sends and Shift+Enter starts a new line.
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && target && target.matches('.sp-chat textarea')) {
            event.preventDefault();
            target.closest('.sp-chat').querySelector('[data-send]').click();
            return;
        }
        // While presenting, the keys move through the slides; focused buttons must not react to them.
        if (root.querySelector('.sp-presentation')) {
            if (!ctrl && presentationKeys.has(key)) {
                event.preventDefault();
                send('OnKey', { key: event.key, ctrl: false, shift: event.shiftKey });
            }
            return;
        }
        const text = editor();
        if (text && text.contains(event.target)) {
            if (event.key === 'Escape') {
                event.preventDefault();
                send('OnLeaveText', readText());
            } else if (ctrl && formatKeys.has(key)) {
                event.preventDefault();
                send('OnToggle', key);
            } else if (ctrl && key === 's') {
                event.preventDefault();
                send('OnKey', { key: 's', ctrl: true, shift: false });
            }
            return;
        }
        // In a dialog field the buttons do the formatting, so the browser never adds markup of its own.
        const field = target && target.closest('.sp-rich-field');
        if (field && ctrl && formatKeys.has(key)) {
            event.preventDefault();
            field.querySelector(`[data-format="${key}"]`).click();
            return;
        }
        if (ctrl && key === 's') event.preventDefault();
        if (root.querySelector('.sp-backdrop')) return;
        // Fields keep their own editing keys. A list keeps the arrows but not the shortcuts of the editor.
        if (target && target.closest('input:not([type=checkbox], [type=radio], [type=color], [type=file]), textarea, [contenteditable="true"]')) return;
        if (!ctrl && target && target.closest('select')) return;
        if (ctrl ? !shortcuts.has(key) : !plainKeys.has(key)) return;
        event.preventDefault();
        send('OnKey', { key: event.key, ctrl, shift: event.shiftKey });
    }

    // Remembers the selection of a surface, which a click on a button or a list takes away.
    function onSelectionChange() {
        const node = document.getSelection().anchorNode;
        const element = node && (node.nodeType === Node.ELEMENT_NODE ? node : node.parentElement);
        const text = element && element.closest(surfaces);
        if (!text) return;
        const range = selectedRange(text);
        if (range) text.lastRange = range;
    }

    // Only plain text comes in, so no foreign markup enters the document.
    function onPaste(event) {
        if (!event.target.closest || !event.target.closest(surfaces)) return;
        event.preventDefault();
        document.execCommand('insertText', false, event.clipboardData.getData('text/plain'));
    }

    // A slide of another document dragged onto the slide being edited.
    const offered = 'application/x-storypoint-slide';
    const dropsHere = event => event.dataTransfer?.types.includes(offered) && event.target.closest?.('[data-drop="slides"]') && canvas();

    function onDragOver(event) {
        if (!dropsHere(event)) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'copy';
    }

    function onDrop(event) {
        if (dropsHere(event)) {
            event.preventDefault();
            const at = new DOMPoint(event.clientX, event.clientY).matrixTransform(canvas().getScreenCTM().inverse());
            send('OnDropSlide', { slide: event.dataTransfer.getData(offered), x: at.x, y: at.y });
        } else if (event.target.closest && event.target.closest(surfaces)) event.preventDefault();
    }

    // Some browsers start a drag only when it carries data. What is moved is decided in C#.
    function onDragStart(event) {
        const source = event.target.closest && event.target.closest('[data-source-slide]');
        if (source) {
            event.dataTransfer.setData(offered, source.dataset.sourceSlide);
            event.dataTransfer.effectAllowed = 'copy';
            return;
        }
        const tile = event.target.closest && event.target.closest('[data-slide]');
        if (tile) event.dataTransfer.setData('text/plain', tile.dataset.slide);
    }

    function onBeforeUnload(event) {
        if (dirty) event.preventDefault();
    }

    root.addEventListener('pointerdown', onPointerDown);
    root.addEventListener('paste', onPaste);
    root.addEventListener('dragover', onDragOver);
    root.addEventListener('drop', onDrop);
    root.addEventListener('dragstart', onDragStart);
    window.addEventListener('pointermove', onPointerMove);
    window.addEventListener('pointerup', onPointerUp);
    window.addEventListener('pointercancel', onPointerUp);
    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('beforeunload', onBeforeUnload);
    document.addEventListener('selectionchange', onSelectionChange);
    document.addEventListener('fullscreenchange', onFullscreenChange);

    // In a window without a title bar of its own, tells the window where the one of the editor is.
    let stopWatching = () => { };
    function watchTitleBar() {
        let wanted = false;
        let last = '';
        const area = element => {
            const r = element.getBoundingClientRect();
            return { x: r.x, y: r.y, width: r.width, height: r.height };
        };
        async function report() {
            wanted = false;
            const shown = root.querySelector('.sp-titlebar');
            const bar = shown ? area(shown) : { x: 0, y: 0, width: window.innerWidth, height: 48 };
            // Under a dialog or a presentation the whole bar receives clicks, and nothing moves the window. (Saying
            // that there is no bar is not enough: the window would then use one of its own.) The buttons of the
            // window, at the right, are always left to it.
            const covered = !shown || root.querySelector('.sp-backdrop, .sp-presentation');
            const reserved = shown ? parseFloat(getComputedStyle(shown).paddingRight) : 140;
            const controls = covered
                ? [{ x: bar.x, y: bar.y, width: Math.max(bar.width - reserved, 0), height: bar.height }]
                : [...shown.querySelectorAll('button, input')].map(area);
            const message = { bar, controls };
            const key = JSON.stringify(message) + window.devicePixelRatio;
            if (key === last) return;
            last = key;
            const buttons = await dotnet.invokeMethodAsync('OnTitleBar', message.bar, message.controls);
            const current = root.querySelector('.sp-titlebar');
            if (current && buttons > 0) {
                current.style.setProperty('--sp-window-buttons', buttons + 'px');
                // The new margin moves the controls: measure again.
                schedule();
            }
        }
        function schedule() {
            if (wanted) return;
            wanted = true;
            requestAnimationFrame(report);
        }
        const changes = new MutationObserver(schedule);
        changes.observe(root, { childList: true, subtree: true });
        window.addEventListener('resize', schedule);
        // The window learns its own size a little after the page does.
        const later = setTimeout(() => { last = ''; schedule(); }, 800);
        stopWatching = () => {
            changes.disconnect();
            window.removeEventListener('resize', schedule);
            clearTimeout(later);
        };
        schedule();
    }

    return {
        watchTitleBar,
        fullscreen,
        readText,
        focusText: range => focusElement(editor(), range),
        setDirty: value => { dirty = value; },
        dispose: () => {
            stopWatching();
            root.removeEventListener('pointerdown', onPointerDown);
            root.removeEventListener('paste', onPaste);
            root.removeEventListener('dragover', onDragOver);
            root.removeEventListener('drop', onDrop);
            root.removeEventListener('dragstart', onDragStart);
            window.removeEventListener('pointermove', onPointerMove);
            window.removeEventListener('pointerup', onPointerUp);
            window.removeEventListener('pointercancel', onPointerUp);
            window.removeEventListener('keydown', onKeyDown);
            window.removeEventListener('beforeunload', onBeforeUnload);
            document.removeEventListener('selectionchange', onSelectionChange);
            document.removeEventListener('fullscreenchange', onFullscreenChange);
        }
    };
}
