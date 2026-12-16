interface CalcResult {
    add1: number;
    add2: number;
    add3: number;
    ans: number;
}

class TripleAddApp {
    private readonly statusDot: HTMLElement;
    private readonly statusEl: HTMLElement;
    private readonly add1Input: HTMLInputElement;
    private readonly add2Input: HTMLInputElement;
    private readonly add3Input: HTMLInputElement;
    private readonly resultEl: HTMLElement;
    private readonly btnCalc: HTMLButtonElement;
    private readonly messageEl: HTMLElement;
    private readonly pollLogEl: HTMLElement;
    private connected: boolean = false;
    private firstReadDone: boolean = false;

    constructor() {
        const statusEl = document.getElementById('status');
        const statusDot = statusEl?.querySelector('.status-dot') as HTMLElement;
        const add1Input = document.getElementById('add1') as HTMLInputElement;
        const add2Input = document.getElementById('add2') as HTMLInputElement;
        const add3Input = document.getElementById('add3') as HTMLInputElement;
        const resultEl = document.getElementById('result');
        const btnCalc = document.getElementById('btn-calc') as HTMLButtonElement;
        const messageEl = document.getElementById('calc-message');
        const pollLogEl = document.getElementById('poll-log');

        if (!statusEl || !statusDot || !add1Input || !add2Input || !add3Input || !resultEl || !btnCalc || !messageEl || !pollLogEl) {
            throw new Error('Required DOM elements not found');
        }

        this.statusEl = statusEl;
        this.statusDot = statusDot;
        this.add1Input = add1Input;
        this.add2Input = add2Input;
        this.add3Input = add3Input;
        this.resultEl = resultEl;
        this.btnCalc = btnCalc;
        this.messageEl = messageEl;
        this.pollLogEl = pollLogEl;

        this.btnCalc.addEventListener('click', () => this.calculate());

        this.startPolling();
    }

    private startPolling(): void {
        this.fetchData();
        setInterval(() => this.fetchData(), 1000);
    }

    private async fetchData(): Promise<void> {
        try {
            const response = await fetch('/api/calc');
            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }
            const data: CalcResult = await response.json();
            this.updateDisplay(data);
            this.setStatus(true);
        } catch {
            this.setStatus(false);
        }
    }

    private setStatus(connected: boolean): void {
        if (connected === this.connected) return;
        this.connected = connected;
        if (connected) {
            this.statusDot.className = 'status-dot connected';
            this.statusEl.lastChild!.textContent = ' Connected';
        } else {
            this.statusDot.className = 'status-dot error';
            this.statusEl.lastChild!.textContent = ' Disconnected';
        }
    }

    private updateDisplay(data: CalcResult): void {
        if (!this.firstReadDone) {
            this.firstReadDone = true;
            this.add1Input.value = String(data.add1);
            this.add2Input.value = String(data.add2);
            this.add3Input.value = String(data.add3);
            this.resultEl.textContent = String(data.ans);
        } else {
            const now = new Date();
            const time = now.toLocaleTimeString('zh-CN', { hour12: false });
            const entry = document.createElement('div');
            entry.className = 'poll-log-entry';
            entry.innerHTML = `<span class="poll-log-time">[${time}]</span>A=${data.add1}  B=${data.add2}  C=${data.add3}  Result=${data.ans}`;
            this.pollLogEl.insertBefore(entry, this.pollLogEl.firstChild);
        }
    }

    private async calculate(): Promise<void> {
        const add1 = parseInt(this.add1Input.value) || 0;
        const add2 = parseInt(this.add2Input.value) || 0;
        const add3 = parseInt(this.add3Input.value) || 0;

        this.btnCalc.disabled = true;
        this.messageEl.textContent = 'Writing to PLC...';
        this.messageEl.className = 'text-muted';

        try {
            const response = await fetch('/api/calc', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ add1, add2, add3 })
            });

            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }

            this.messageEl.textContent = 'Values written successfully';
            this.messageEl.className = 'success';
            this.firstReadDone = false;
        } catch {
            this.messageEl.textContent = 'Failed to write values';
            this.messageEl.className = 'error';
        } finally {
            this.btnCalc.disabled = false;
            setTimeout(() => {
                this.messageEl.textContent = '';
            }, 3000);
        }
    }
}

document.addEventListener('DOMContentLoaded', () => {
    new TripleAddApp();
});
