// The microphone of the browser (or of the web view of the desktop application). Recognition happens in C#.
export async function start(dotnet) {
    const media = await navigator.mediaDevices.getUserMedia({
        audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true }
    });
    let context = null;
    const release = async () => {
        media.getTracks().forEach(track => track.stop());
        if (context && context.state !== 'closed') await context.close();
    };
    try {
        // The context resamples the microphone to the rate the recognizer takes.
        context = new AudioContext({ sampleRate: 16000 });
        await context.audioWorklet.addModule(new URL('./capture-worklet.js', import.meta.url));
        const node = new AudioWorkletNode(context, 'storypoint-capture', { numberOfInputs: 1, numberOfOutputs: 0 });
        let delivered = Promise.resolve();
        let flushed;
        const done = new Promise(resolve => { flushed = resolve; });
        node.port.onmessage = event => {
            if (event.data === null) flushed();
            // One piece at a time, in order. A failed delivery means the page is closing.
            else delivered = delivered.then(() => dotnet.invokeMethodAsync('OnAudio', new Uint8Array(event.data))).catch(() => { });
        };
        context.createMediaStreamSource(media).connect(node);
        await context.resume();
        return {
            stop: async () => {
                node.port.postMessage('stop');
                await Promise.race([done, new Promise(resolve => setTimeout(resolve, 500))]);
                await delivered;
                await release();
            }
        };
    } catch (error) {
        await release();
        throw error;
    }
}
