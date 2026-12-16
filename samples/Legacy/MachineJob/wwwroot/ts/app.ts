interface SensorData {
    id: string;
    name: string;
    value: number;
}

interface JobStatus {
    sensors: SensorData[];
    timestamp: number;
}

class MachineJobApp {
    private readonly container: HTMLElement;
    private readonly statusEl: HTMLElement;
    private readonly statusDot: HTMLElement;
    private readonly pollLogEl: HTMLElement;
    private connected: boolean = false;
    private firstReadDone: boolean = false;

    constructor() {
        const container = document.getElementById('sensor-cards');
        const status = document.getElementById('status');
        const pollLogEl = document.getElementById('poll-log');
        if (!container || !status || !pollLogEl) {
            throw new Error('Required DOM elements not found');
        }
        this.container = container;
        this.statusEl = status;
        this.statusDot = status.querySelector('.status-dot') as HTMLElement;
        this.pollLogEl = pollLogEl;
        this.startPolling();
    }

    private startPolling(): void {
        this.fetchData();
        setInterval(() => this.fetchData(), 1000);
    }

    private async fetchData(): Promise<void> {
        try {
            const response = await fetch('/api/job');
            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }
            const data: JobStatus = await response.json();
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

    private render(data: JobStatus): void {
        if (!this.firstReadDone) {
            this.firstReadDone = true;
            this.container.innerHTML = data.sensors.map(s => this.createCard(s)).join('');
        } else {
            data.sensors.forEach(s => this.updateCard(s));
            const now = new Date();
            const time = now.toLocaleTimeString('zh-CN', { hour12: false });
            const values = data.sensors.map(s => `${s.id}=${s.value}`).join('  ');
            const entry = document.createElement('div');
            entry.className = 'poll-log-entry';
            entry.innerHTML = `<span class="poll-log-time">[${time}]</span>${values}`;
            this.pollLogEl.insertBefore(entry, this.pollLogEl.firstChild);
        }
    }

    private createCard(sensor: SensorData): string {
        const valueClass = sensor.value >= 0 ? 'sensor-positive' : 'sensor-negative';
        const barWidth = Math.min(Math.abs(sensor.value) / 10, 100);
        return `
            <div class="col-6 col-md-4 col-lg-2" data-id="${sensor.id}">
                <div class="sensor-card">
                    <div class="sensor-id">${sensor.id}</div>
                    <div class="sensor-name">${sensor.name}</div>
                    <div class="sensor-value ${valueClass}">${sensor.value}</div>
                    <div class="sensor-bar-track">
                        <div class="sensor-bar-fill ${valueClass}" style="width: ${barWidth}%"></div>
                    </div>
                </div>
            </div>`;
    }

    private updateCard(sensor: SensorData): void {
        const col = this.container.querySelector(`[data-id="${sensor.id}"]`);
        if (!col) return;
        const valueEl = col.querySelector('.sensor-value');
        const barEl = col.querySelector('.sensor-bar-fill');
        if (!valueEl || !barEl) return;

        const valueClass = sensor.value >= 0 ? 'sensor-positive' : 'sensor-negative';
        valueEl.textContent = String(sensor.value);
        valueEl.className = `sensor-value ${valueClass}`;
        const barWidth = Math.min(Math.abs(sensor.value) / 10, 100);
        barEl.className = `sensor-bar-fill ${valueClass}`;
        (barEl as HTMLElement).style.width = `${barWidth}%`;
    }
}

document.addEventListener('DOMContentLoaded', () => {
    new MachineJobApp();
});
