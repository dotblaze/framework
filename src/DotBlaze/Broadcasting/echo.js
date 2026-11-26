// DotBlaze broadcasting client: a small Laravel Echo for DotBlaze's SignalR hub. Needs @microsoft/signalr (window.signalR).
//
//   const echo = new DotBlazeEcho();                        // connects to /broadcasting
//   echo.channel("posts").listen("PostCreated", e => ...);
//   echo.private("orders.1").listen("OrderShipped", e => ...);
//   echo.join("chat.1").here(users => ...).joining(u => ...).leaving(u => ...);
//   echo.notification(n => ...);                            // the user's broadcast notifications
(function () {
  "use strict";

  class EchoChannel {
    constructor(echo, name) {
      this.echo = echo;
      this.name = name;
      this.listeners = {};
      this.callbacks = { here: [], joining: [], leaving: [], error: [], subscribed: [] };
      this.members = [];
    }
    listen(event, callback) { (this.listeners[event] ??= []).push(callback); return this; }
    stopListening(event) { delete this.listeners[event]; return this; }
    subscribed(callback) { this.callbacks.subscribed.push(callback); return this; }
    error(callback) { this.callbacks.error.push(callback); return this; }
    // Presence channels.
    here(callback) { this.callbacks.here.push(callback); if (this.joined) callback(this.members); return this; }
    joining(callback) { this.callbacks.joining.push(callback); return this; }
    leaving(callback) { this.callbacks.leaving.push(callback); return this; }

    emit(event, data) { for (const callback of this.listeners[event] ?? []) callback(data); }
    presence(type, member) {
      const key = JSON.stringify(member);
      if (type === "joining" && !this.members.some(m => JSON.stringify(m) === key)) this.members.push(member);
      if (type === "leaving") this.members = this.members.filter(m => JSON.stringify(m) !== key);
      for (const callback of this.callbacks[type]) callback(member);
    }
    async subscribe() {
      try {
        const members = await this.echo.connection.invoke("Subscribe", this.name);
        this.joined = true;
        for (const callback of this.callbacks.subscribed) callback();
        if (members) {
          this.members = members;
          for (const callback of this.callbacks.here) callback(members);
        }
      } catch (e) {
        for (const callback of this.callbacks.error) callback(e);
        if (this.callbacks.error.length === 0) console.error(`[echo] ${this.name}:`, e);
      }
    }
  }

  class DotBlazeEcho {
    constructor({ url = "/broadcasting" } = {}) {
      this.channels = {};
      this.notifications = [];
      this.connection = new signalR.HubConnectionBuilder().withUrl(url).withAutomaticReconnect().build();
      this.connection.on("broadcast", m => this.channels[m.channel]?.emit(m.event, m.data));
      this.connection.on("presence", m => this.channels[m.channel]?.presence(m.type, m.member));
      this.connection.on("notification", n => this.notifications.forEach(callback => callback(n)));
      this.connection.onreconnected(() => { this.shareSocketId(); Object.values(this.channels).forEach(c => c.subscribe()); });
      this.ready = this.connection.start().then(() => this.shareSocketId());
    }
    channel(name) { return this.subscribe(name); }
    private(name) { return this.subscribe("private-" + name); }
    join(name) { return this.subscribe("presence-" + name); }
    leave(name) {
      for (const full of [name, "private-" + name, "presence-" + name]) {
        if (!this.channels[full]) continue;
        delete this.channels[full];
        this.ready.then(() => this.connection.invoke("Unsubscribe", full));
      }
    }
    notification(callback) { this.notifications.push(callback); return this; }
    socketId() { return this.connection.connectionId; }

    subscribe(full) {
      if (this.channels[full]) return this.channels[full];
      const channel = this.channels[full] = new EchoChannel(this, full);
      this.ready.then(() => channel.subscribe());
      return channel;
    }
    // Sent as X-Socket-ID by live components, so Broadcast.Send(...).ToOthers() can skip this browser.
    shareSocketId() { window.DotBlazeSocketId = this.connection.connectionId; }
  }

  window.DotBlazeEcho = DotBlazeEcho;
})();
