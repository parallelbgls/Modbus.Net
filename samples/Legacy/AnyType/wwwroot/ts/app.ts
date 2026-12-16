interface DataItem {
    id: string;
    name: string;
    address: string;
    value: string;
    dataType: string;
}

class AnyTypeApp {
    private readonly container: HTMLElement;
    private readonly statusEl: HTMLElement;
    private readonly statusDot: HTMLElement;
    private connected: boolean = false;

    constructor() {
        const container = document.getElementById('data-cards');
        const status = document.getElementById('status');
        if (!container || !status) {
            throw new Error('Required DOM elements not found');
        }
        this.container = container;
        this.statusEl = status;
        this.statusDot = status.querySelector('.status-dot') as HTMLElement;
        this.startPolling();
    }

    private startPolling(): void {
        this.fetchData();
        setInterval(() => this.fetchData(), 1000);
    }

    private async fetchData(): Promise<void> {
        try {
            const response = await fetch('/api/data');
            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }
            const data: DataItem[] = await response.json();
            this.render(data);
            this.setStatus(true);
        } catch (err) {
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

    private render(items: DataItem[]): void {
        if (this.container.children.length === 0) {
            this.container.innerHTML = items.map(item => this.createCard(item)).join('');
        } else {
            items.forEach(item => this.updateCard(item));
        }
    }

    private createCard(item: DataItem): string {
        const typeClass = item.dataType.toLowerCase();
        const isBool = item.dataType === 'Bool';
        let valueClass = 'card-value';
        if (isBool) {
            valueClass += item.value === 'True' ? ' bool-true' : ' bool-false';
        }
        const displayValue = isBool
            ? (item.value === 'True' ? 'TRUE' : 'FALSE')
            : item.value;

        return `
            <div class="col-6 col-md-4 col-lg-3" data-id="${item.id}">
                <div class="data-card">
                    <div class="d-flex justify-content-between align-items-start">
                        <span class="card-id">${item.id}</span>
                        <span class="type-badge ${typeClass}">${item.dataType}</span>
                    </div>
                    <div class="card-name">${item.name}</div>
                    <div class="card-address">${item.address}</div>
                    <div class="${valueClass}">${displayValue}</div>
                </div>
            </div>`;
    }

    private updateCard(item: DataItem): void {
        const col = this.container.querySelector(`[data-id="${item.id}"]`);
        if (!col) return;
        const valueEl = col.querySelector('.card-value');
        if (!valueEl) return;

        const isBool = item.dataType === 'Bool';
        const displayValue = isBool
            ? (item.value === 'True' ? 'TRUE' : 'FALSE')
            : item.value;

        valueEl.textContent = displayValue;
        valueEl.className = 'card-value';
        if (isBool) {
            valueEl.classList.add(item.value === 'True' ? 'bool-true' : 'bool-false');
        }
    }
}

document.addEventListener('DOMContentLoaded', () => {
    new AnyTypeApp();
});
