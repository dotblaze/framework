import Chart from 'chart.js/auto';
import './chartjs-example.css';

// A custom element pairs setup/cleanup even when a page fragment is removed and reinserted.
class ChartJsExample extends HTMLElement {
    connectedCallback() {
        this.renderChart();
        document.addEventListener('fi-theme-changed', this.renderChart);
    }

    disconnectedCallback() {
        document.removeEventListener('fi-theme-changed', this.renderChart);
        this.chart?.destroy();
        this.chart = null;
    }

    renderChart = () => {
        this.chart?.destroy();
        this.chart = null;
        const status = this.querySelector('[data-chartjs-status]');
        try {
            const rows = [...this.querySelectorAll('tbody tr')];
            const labels = rows.map(row => row.cells[0].textContent.trim());
            const values = rows.map(row => Number(row.cells[1].textContent));
            if (!values.length || values.some(value => !Number.isFinite(value) || value < 0)) {
                throw new Error('Expected non-negative post counts.');
            }
            const css = getComputedStyle(this);
            const color = name => css.getPropertyValue(name).trim();
            this.chart = new Chart(this.querySelector('canvas'), {
                type: 'bar',
                data: {
                    labels,
                    datasets: [{
                        label: 'Posts', data: values,
                        backgroundColor: color('--sample-series'),
                        maxBarThickness: 24, borderRadius: 4
                    }]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    animation: false,
                    plugins: { legend: { display: false } },
                    scales: {
                        x: { ticks: { color: color('--sample-ink') }, grid: { display: false } },
                        y: {
                            beginAtZero: true,
                            ticks: { precision: 0, color: color('--sample-ink') },
                            grid: { color: color('--sample-grid') },
                            title: { display: true, text: 'Posts', color: color('--sample-ink') }
                        }
                    }
                }
            });
            status.hidden = true;
        } catch (error) {
            Chart.getChart(this.querySelector('canvas'))?.destroy();
            status.textContent = 'The chart is unavailable. Read the data table below.';
            status.hidden = false;
            console.error('Chart.js sample:', error);
        }
    };
}

if (!customElements.get('sample-chartjs')) {
    customElements.define('sample-chartjs', ChartJsExample);
}
