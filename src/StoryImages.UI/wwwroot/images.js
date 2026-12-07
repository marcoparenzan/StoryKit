// Browser-only parts of StoryImages: a key, pasting, screen capture and scrolling. All logic lives in C#.

export function attach(root) {
    function onKeyDown(event) {
        // In the message box, Enter sends and Shift+Enter starts a new line.
        if (event.key !== 'Enter' || event.shiftKey || event.isComposing || !event.target.matches?.('[data-composer]')) return;
        event.preventDefault();
        event.target.closest('.si-composer').querySelector('[data-send]').click();
    }

    // Where a picture taken from here goes: the pictures of its zone (references, style), or else the message.
    function inputFor(element) {
        const zone = element?.closest?.('[data-paste-zone]');
        return zone ? zone.querySelector('input[type="file"][data-picture]') : root.querySelector('input[type="file"][data-attach]');
    }

    // Ctrl+V with a picture: to the zone under the pointer, else to the message, else to the only zone there is.
    // Text is pasted as usual.
    function onPaste(event) {
        const images = [...(event.clipboardData?.files ?? [])].filter(file => file.type.startsWith('image/'));
        if (images.length === 0 || document.querySelector('dialog[open], [role="dialog"]')) return;
        const zone = root.querySelector('[data-paste-zone]:hover');
        const input = (zone ? inputFor(zone) : null)
            ?? root.querySelector('input[type="file"][data-attach]')
            ?? root.querySelector('[data-paste-zone] input[type="file"][data-picture]');
        if (give(input, images.map((file, i) => named(file, 'clipboard', i)))) event.preventDefault();
    }

    async function pasteButton(button) {
        try {
            const files = [];
            for (const item of await navigator.clipboard.read()) {
                const type = item.types.find(t => t.startsWith('image/'));
                if (type) files.push(named(await item.getType(type), 'clipboard', files.length));
            }
            if (files.length === 0) alert('There is no picture in the clipboard.');
            else give(inputFor(button), files);
        } catch (error) {
            alert(`The clipboard could not be read (${error.message}). Move the pointer here and press Ctrl+V.`);
        }
    }

    // Started here and not in C#: the browser allows a capture only as the direct answer to a click.
    async function onClick(event) {
        const paste = event.target.closest?.('[data-paste]');
        if (paste) return pasteButton(paste);
        const capture = event.target.closest?.('[data-capture]');
        if (!capture) return;
        let stream;
        try {
            stream = await navigator.mediaDevices.getDisplayMedia({ video: true, audio: false });
            const video = document.createElement('video');
            video.muted = true;
            video.srcObject = stream;
            await video.play();
            const canvas = document.createElement('canvas');
            canvas.width = video.videoWidth;
            canvas.height = video.videoHeight;
            canvas.getContext('2d').drawImage(video, 0, 0);
            stream.getTracks().forEach(track => track.stop());
            const part = await choosePart(canvas);
            const blob = part && await new Promise(done => part.toBlob(done, 'image/png'));
            if (blob) give(inputFor(capture), [named(blob, 'screen', 0)]);
        } catch (error) {
            // Closing the browser's choice of window is not an error.
            if (error.name !== 'NotAllowedError') alert(`The screen could not be captured: ${error.message}`);
        } finally {
            stream?.getTracks().forEach(track => track.stop());
        }
    }

    root.addEventListener('keydown', onKeyDown);
    root.addEventListener('click', onClick);
    document.addEventListener('paste', onPaste);
    return {
        dispose: () => {
            root.removeEventListener('keydown', onKeyDown);
            root.removeEventListener('click', onClick);
            document.removeEventListener('paste', onPaste);
        }
    };
}

// Shows what was captured and lets a rectangle be drawn over it. Gives the part chosen, all of it, or null.
function choosePart(picture) {
    return new Promise(done => {
        const element = (tag, className, text) => {
            const made = document.createElement(tag);
            made.className = className;
            if (text) made.textContent = text;
            return made;
        };
        const overlay = element('div', 'si-crop');
        overlay.setAttribute('role', 'dialog');
        overlay.setAttribute('aria-label', 'Choose the part to keep');
        const bar = element('div', 'si-crop-bar');
        const use = element('button', 'primary', 'Use the selection');
        const all = element('button', '', 'Take it all');
        const cancel = element('button', '', 'Cancel');
        use.type = all.type = cancel.type = 'button';
        use.disabled = true;
        bar.append(element('span', '', 'Drag over the part you want.'), use, all, cancel);
        const stage = element('div', 'si-crop-stage');
        const box = element('div', 'si-crop-box');
        box.hidden = true;
        stage.append(picture, box);
        overlay.append(bar, stage);

        let start = null;
        let chosen = null;
        // A point of the pointer, inside the picture as it is shown.
        const at = event => {
            const shown = picture.getBoundingClientRect();
            return {
                x: Math.min(Math.max(event.clientX - shown.left, 0), shown.width),
                y: Math.min(Math.max(event.clientY - shown.top, 0), shown.height),
            };
        };
        picture.addEventListener('pointerdown', event => {
            event.preventDefault();
            picture.setPointerCapture(event.pointerId);
            start = at(event);
        });
        picture.addEventListener('pointermove', event => {
            if (!start) return;
            const now = at(event);
            chosen = {
                x: Math.min(start.x, now.x), y: Math.min(start.y, now.y),
                width: Math.abs(now.x - start.x), height: Math.abs(now.y - start.y),
            };
            Object.assign(box.style, { left: `${chosen.x}px`, top: `${chosen.y}px`, width: `${chosen.width}px`, height: `${chosen.height}px` });
            box.hidden = false;
            use.disabled = chosen.width < 8 || chosen.height < 8;
        });
        picture.addEventListener('pointerup', () => start = null);

        const finish = result => {
            document.removeEventListener('keydown', onKey, true);
            overlay.remove();
            done(result);
        };
        const cut = () => {
            const scale = picture.width / picture.getBoundingClientRect().width;
            const part = document.createElement('canvas');
            part.width = Math.round(chosen.width * scale);
            part.height = Math.round(chosen.height * scale);
            part.getContext('2d').drawImage(picture, chosen.x * scale, chosen.y * scale, part.width, part.height, 0, 0, part.width, part.height);
            finish(part);
        };
        const onKey = event => {
            if (event.key === 'Escape') finish(null);
            else if (event.key === 'Enter' && !use.disabled) cut();
            else return;
            event.preventDefault();
            event.stopPropagation();
        };
        use.addEventListener('click', cut);
        all.addEventListener('click', () => finish(picture));
        cancel.addEventListener('click', () => finish(null));
        document.addEventListener('keydown', onKey, true);
        document.body.append(overlay);
    });
}

function named(blob, origin, index) {
    const time = new Date().toTimeString().slice(0, 8).replaceAll(':', '');
    const extension = blob.type.split('/')[1] === 'jpeg' ? 'jpg' : blob.type.split('/')[1];
    return new File([blob], `${origin}-${time}${index ? `-${index + 1}` : ''}.${extension}`, { type: blob.type });
}

// Hands the files to a file input, so that they take the same way as files chosen by hand.
function give(input, files) {
    if (!input) return false;
    const transfer = new DataTransfer();
    files.forEach(file => transfer.items.add(file));
    input.files = transfer.files;
    input.dispatchEvent(new Event('change', { bubbles: true }));
    return true;
}

// Keeps the newest message in sight.
export function scrollToEnd(element) {
    if (element) element.scrollTop = element.scrollHeight;
}
