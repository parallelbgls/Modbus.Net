interface LampState {
    mainLamp: string;
    subLamp: string;
    isStarted: boolean;
    mode: number;
}

class CrossLampApp {
    private readonly statusDot: HTMLElement;
    private readonly statusEl: HTMLElement;
    private readonly mainLight: HTMLElement;
    private readonly subLight: HTMLElement;
    private readonly mainLabel: HTMLElement;
    private readonly subLabel: HTMLElement;
    private readonly btnStart: HTMLButtonElement;
    private readonly btnStop: HTMLButtonElement;
    private readonly btnYellowFlash: HTMLButtonElement;
    private readonly btnRedFlash: HTMLButtonElement;
    private readonly runStatus: HTMLElement;
    private connected: boolean = false;

    constructor() {
        const statusEl = document.getElementById('status');
        const statusDot = statusEl?.querySelector('.status-dot') as HTMLElement;
        const mainLight = document.getElementById('main-light');
        const subLight = document.getElementById('sub-light');
        const mainLabel = document.getElementById('main-label');
        const subLabel = document.getElementById('sub-label');
        const btnStart = document.getElementById('btn-start') as HTMLButtonElement;
        const btnStop = document.getElementById('btn-stop') as HTMLButtonElement;
        const btnYellowFlash = document.getElementById('btn-yellow-flash') as HTMLButtonElement;
        const btnRedFlash = document.getElementById('btn-red-flash') as HTMLButtonElement;
        const runStatus = document.getElementById('run-status');

        if (!statusEl || !statusDot || !mainLight || !subLight || !mainLabel || !subLabel || !btnStart || !btnStop || !btnYellowFlash || !btnRedFlash || !runStatus) {
            throw new Error('Required DOM elements not found');
        }

        this.statusEl = statusEl;
        this.statusDot = statusDot;
        this.mainLight = mainLight;
        this.subLight = subLight;
        this.mainLabel = mainLabel;
        this.subLabel = subLabel;
        this.btnStart = btnStart;
        this.btnStop = btnStop;
        this.btnYellowFlash = btnYellowFlash;
        this.btnRedFlash = btnRedFlash;
        this.runStatus = runStatus;

        this.btnStart.addEventListener('click', () => this.sendCommand('start'));
        this.btnStop.addEventListener('click', () => this.sendCommand('stop'));
        this.btnYellowFlash.addEventListener('click', () => this.sendCommand('yellow-flash'));
        this.btnRedFlash.addEventListener('click', () => this.sendCommand('red-flash'));

        this.startPolling();
    }

    private startPolling(): void {
        this.fetchState();
        setInterval(() => this.fetchState(), 500);
    }

    private async fetchState(): Promise<void> {
        try {
            const response = await fetch('/api/lamp');
            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }
            const data: LampState = await response.json();
            this.render(data);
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

    private render(state: LampState): void {
        this.updateLight(this.mainLight, this.mainLabel, state.mainLamp);
        this.updateLight(this.subLight, this.subLabel, state.subLamp);
        this.updateRunStatus(state.mode);
    }

    private updateLight(container: HTMLElement, label: HTMLElement, color: string): void {
        const lights = container.querySelectorAll('.light');
        lights.forEach(light => {
            light.classList.remove('active');
            const lightColor = light.getAttribute('data-color');
            if (lightColor === color.toLowerCase()) {
                light.classList.add('active');
            }
        });

        label.textContent = color === 'Off' ? '灭' : color;
        label.className = 'light-label text-center mt-2';
        label.classList.add(color.toLowerCase());
    }

    private updateRunStatus(mode: number): void {
        switch (mode) {
            case 0:
                this.runStatus.textContent = 'Stopped';
                this.runStatus.className = 'badge stopped';
                this.btnStart.disabled = false;
                this.btnStop.disabled = true;
                this.btnYellowFlash.disabled = false;
                this.btnRedFlash.disabled = false;
                break;
            case 1:
                this.runStatus.textContent = 'Running';
                this.runStatus.className = 'badge running';
                this.btnStart.disabled = true;
                this.btnStop.disabled = false;
                this.btnYellowFlash.disabled = false;
                this.btnRedFlash.disabled = false;
                break;
            case 2:
                this.runStatus.textContent = 'Yellow Flash';
                this.runStatus.className = 'badge running';
                this.btnStart.disabled = false;
                this.btnStop.disabled = false;
                this.btnYellowFlash.disabled = true;
                this.btnRedFlash.disabled = false;
                break;
            case 3:
                this.runStatus.textContent = 'Red Flash';
                this.runStatus.className = 'badge running';
                this.btnStart.disabled = false;
                this.btnStop.disabled = false;
                this.btnYellowFlash.disabled = false;
                this.btnRedFlash.disabled = true;
                break;
        }
    }

    private async sendCommand(command: string): Promise<void> {
        try {
            await fetch(`/api/lamp/${command}`, { method: 'POST' });
        } catch {
            // ignore
        }
    }
}

document.addEventListener('DOMContentLoaded', () => {
    new CrossLampApp();
});
