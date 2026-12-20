if ('serviceWorker' in navigator) navigator.serviceWorker.register('./worker.js');
function statusMessage() {
    document.querySelector('[role=status]').textContent = navigator.onLine ? 'Online' : 'Offline. Connect before making changes.';
}
addEventListener('online', statusMessage);
addEventListener('offline', statusMessage);
statusMessage();
