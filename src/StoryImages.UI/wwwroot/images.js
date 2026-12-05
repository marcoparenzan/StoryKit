// Browser-only parts of StoryImages: a key, pasting, screen capture and scrolling. All logic lives in C#.

export function attach(root) {
    function onKeyDown(event) {
        // In the message box, Enter sends and Shift+Enter starts a new line.
        if (event.key !== 'Enter' || event.shiftKey || event.isComposing || !event.target.matches?.('[data-composer]')) return;
        event.preventDefault();
        event.target.closest('.si-composer').querySelector('[data-send]').click();
    }

    // A picture in the clipboard is attached to the message, wherever the focus is. Text is pasted as usual.
    function onPaste(event) {
        const images = [...(event.clipboardData?.files ?? [])].filter(file => file.type.startsWith('image/'));
        if (images.length === 0 || document.querySelector('dialog[open], [role="dialog"]')) return;
        if (give(root, images.map((file, i) => named(file, 'clipboard', i)))) event.preventDefault();
    }

    // Started here and not in C#: the browser allows a capture only as the direct answer to a click.
    async function onClick(event) {
        if (!event.target.closest?.('[data-capture]')) return;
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
            if (blob) give(root, [named(blob, 'screen', 0)]);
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

// Hands the files to the "Attach" input, so that they take the same way as files chosen by hand.
function give(root, files) {
    const input = root.querySelector('input[type="file"][data-attach]');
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
