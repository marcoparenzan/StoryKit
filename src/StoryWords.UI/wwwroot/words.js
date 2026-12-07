// Browser-only parts of StoryWords: a key and scrolling. All logic lives in C#.

export function attach(root) {
    function onKeyDown(event) {
        // In the message box, Enter sends and Shift+Enter starts a new line.
        if (event.key !== 'Enter' || event.shiftKey || event.isComposing || !event.target.matches?.('[data-composer]')) return;
        event.preventDefault();
        event.target.closest('.sw-composer').querySelector('[data-send]').click();
    }

    root.addEventListener('keydown', onKeyDown);
    return { dispose: () => root.removeEventListener('keydown', onKeyDown) };
}

export function copy(text) {
    return navigator.clipboard.writeText(text);
}

// Keeps the newest message in sight.
export function scrollToEnd(element) {
    if (element) element.scrollTop = element.scrollHeight;
}
