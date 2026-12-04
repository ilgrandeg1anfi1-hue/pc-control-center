import { mount } from 'svelte'
import './app.css'
import App from './App.svelte'

export default mount(App, { target: document.getElementById('app')! })

// offline copy of the interface (see public/sw.js); browsers allow it only over https or on localhost
if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {})
