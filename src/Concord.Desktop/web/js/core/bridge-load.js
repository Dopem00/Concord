// Hands the host lane's js/bridge.js (an ES module, kept as it is) to the classic scripts. Module scripts run before
// DOMContentLoaded, so main.js finds Concord.hostBridge when it starts. From disk (file://, the fake adapter) the import
// fails quietly and nothing needs it.
import { call, on, inWindow } from "../bridge.js";
window.Concord = window.Concord || {};
window.Concord.hostBridge = { call, on, inWindow };
