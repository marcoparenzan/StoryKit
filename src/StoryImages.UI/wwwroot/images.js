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
            const blob = await new Promise(done => canvas.toBlob(done, 'image/png'));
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
