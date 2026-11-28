// Turns the samples of the microphone into 16-bit PCM, in pieces of a tenth of a second.
class PcmCapture extends AudioWorkletProcessor {
    constructor() {
        super();
        this.samples = new Int16Array(1600);
        this.length = 0;
        this.stopped = false;
        // Any message asks to stop: what is left goes out, followed by null.
        this.port.onmessage = () => {
            this.send();
            this.stopped = true;
            this.port.postMessage(null);
        };
    }

    send() {
        if (!this.length) return;
        const piece = this.samples.slice(0, this.length).buffer;
        this.port.postMessage(piece, [piece]);
        this.length = 0;
    }

    process(inputs) {
        const channel = inputs[0] && inputs[0][0];
        if (channel && !this.stopped) {
            for (const sample of channel) {
                const value = Math.max(-1, Math.min(1, sample));
                this.samples[this.length++] = value < 0 ? value * 0x8000 : value * 0x7fff;
                if (this.length === this.samples.length) this.send();
            }
        }
        return !this.stopped;
    }
}

registerProcessor('storypoint-capture', PcmCapture);
