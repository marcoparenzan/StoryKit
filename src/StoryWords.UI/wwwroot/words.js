// Browser-only parts of StoryWords: keys, scrolling and the selected words. All logic lives in C#.

export function attach(root, dotnet) {
    function onKeyDown(event) {
        const target = event.target;
        // In the message box, Enter sends and Shift+Enter starts a new line.
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && target.matches?.('[data-composer]')) {
            event.preventDefault();
            target.closest('.sw-composer').querySelector('[data-send]').click();
            return;
        }
        // Fields keep their own undo.
        if (!(event.ctrlKey || event.metaKey) || target.closest?.('input:not([type=checkbox], [type=color], [type=file]), textarea')) return;
        const key = event.key.toLowerCase();
        if (key !== 'z' && key !== 'y') return;
        event.preventDefault();
        dotnet.invokeMethodAsync('OnUndo', key === 'y' || event.shiftKey);
    }

    window.addEventListener('keydown', onKeyDown);
    return { dispose: () => window.removeEventListener('keydown', onKeyDown) };
}

// Keeps the newest message in sight.
export function scrollToEnd(element) {
    if (element) element.scrollTop = element.scrollHeight;
}

// The words selected inside the text of a message, if any.
export function selectionIn(messageId) {
    const text = document.querySelector(`[data-message="${CSS.escape(messageId)}"] .sw-text`);
    const selection = document.getSelection();
    if (!text || !selection || selection.isCollapsed) return null;
    return text.contains(selection.anchorNode) && text.contains(selection.focusNode) ? selection.toString() : null;
}
