<script lang="ts" module>
  // Simple 24x24 stroke icons (own drawings).
  const P: Record<string, string> = {
    dashboard: 'M4 13a8 8 0 1 1 16 0M12 13l4-4M3 19h18',
    desktop: 'M3 5h18v11H3zM8 20h8M12 16v4',
    apps: 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z',
    folder: 'M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z',
    ai: 'M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8zM18 15l.9 2.1L21 18l-2.1.9L18 21l-.9-2.1L15 18l2.1-.9z',
    tools: 'M14.5 6.5a4 4 0 0 0-5.3 5.3L4 17v3h3l5.2-5.2a4 4 0 0 0 5.3-5.3l-2.5 2.5-2.5-.5-.5-2.5z',
    power: 'M12 3v9M6.3 6.8a8 8 0 1 0 11.4 0',
    bell: 'M6 16V11a6 6 0 0 1 12 0v5l2 2H4zM10 21h4',
    settings: 'M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM19.4 13.5l1.6 1.2-2 3.4-1.9-.7a7 7 0 0 1-2 1.2L14.8 21h-4l-.3-2.4a7 7 0 0 1-2-1.2l-1.9.7-2-3.4 1.6-1.2a7 7 0 0 1 0-2.4L4.6 9.9l2-3.4 1.9.7a7 7 0 0 1 2-1.2L10.8 3h4l.3 2.4a7 7 0 0 1 2 1.2l1.9-.7 2 3.4-1.6 1.2a7 7 0 0 1 0 2.4z',
    more: 'M5 12h.01M12 12h.01M19 12h.01',
    chevron: 'M9 6l6 6-6 6',
    back: 'M15 6l-6 6 6 6',
    up: 'M6 15l6-6 6 6',
    down: 'M6 9l6 6 6-6',
    close: 'M6 6l12 12M18 6L6 18',
    check: 'M5 12.5l4.5 4.5L19 7.5',
    lock: 'M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3',
    face: 'M4 8.5V7a3 3 0 0 1 3-3h1.5M15.5 4H17a3 3 0 0 1 3 3v1.5M20 15.5V17a3 3 0 0 1-3 3h-1.5M8.5 20H7a3 3 0 0 1-3-3v-1.5M8.4 9v1.4M15.6 9v1.4M12.2 9v3.4h-.9M8.8 15.2a4.8 4.8 0 0 0 6.4 0',
    finger: 'M5 15.2c.4-1.2.6-2.4.6-3.7A6.4 6.4 0 0 1 15.4 6M17.8 8.8c.4.9.6 1.8.6 2.7 0 1.8-.1 3.4-.5 5M7.3 18c.8-1.9 1.3-4.1 1.3-6.5a3.4 3.4 0 0 1 6.8 0c0 2.7-.4 5.3-1.3 7.7M12 11.5c0 3.1-.6 6-1.8 8.5M4.2 8.4A8.7 8.7 0 0 1 12 3c1.7 0 3.3.5 4.6 1.3',
    play: 'M8 5v14l11-7z',
    pause: 'M8 5v14M16 5v14',
    next: 'M6 6l8 6-8 6zM18 6v12',
    prev: 'M18 6l-8 6 8 6zM6 6v12',
    volume: 'M4 9h4l5-4v14l-5-4H4zM16.5 8.5a5 5 0 0 1 0 7M19 6a8.5 8.5 0 0 1 0 12',
    mic: 'M12 3a3 3 0 0 1 3 3v6a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3zM5.5 11.5a6.5 6.5 0 0 0 13 0M12 18v3',
    phone: 'M8 3h8a1.5 1.5 0 0 1 1.5 1.5v15A1.5 1.5 0 0 1 16 21H8a1.5 1.5 0 0 1-1.5-1.5v-15A1.5 1.5 0 0 1 8 3zM11 18h2',
    // a handset: to answer, and laid down to hang up
    call: 'M5.4 4h3.3l1.7 4.1-2.1 1.7a12.5 12.5 0 0 0 5.9 5.9l1.7-2.1 4.1 1.7v3.3a1.5 1.5 0 0 1-1.6 1.5A16 16 0 0 1 3.9 5.6 1.5 1.5 0 0 1 5.4 4z',
    hangup: 'M12 8.7c-3.8 0-7 1.1-8.9 2.8-.9.8-.9 2.1-.3 3.1l.7 1.1c.3.5 1 .7 1.5.4l2.8-1.3c.5-.2.7-.7.7-1.2l-.2-1.7a13 13 0 0 1 7.4 0l-.2 1.7c0 .5.2 1 .7 1.2l2.8 1.3c.5.3 1.2.1 1.5-.4l.7-1.1c.6-1 .6-2.3-.3-3.1-1.9-1.7-5.1-2.8-8.9-2.8z',
    mute: 'M4 9h4l5-4v14l-5-4H4zM17 9l5 6M22 9l-5 6',
    refresh: 'M20 11a8 8 0 1 0-2.3 5.7M20 5v6h-6',
    trash: 'M4 7h16M10 7V4h4v3M6 7l1 13h10l1-13',
    upload: 'M12 16V4M7 9l5-5 5 5M4 20h16',
    download: 'M12 4v12M7 11l5 5 5-5M4 20h16',
    search: 'M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM15.5 15.5L20 20',
    plus: 'M12 5v14M5 12h14',
    terminal: 'M3 5h18v14H3zM7 10l3 2.5L7 15M12 15h5',
    stop: 'M7 7h10v10H7z',
    cpu: 'M7 7h10v10H7zM10 3v4M14 3v4M10 17v4M14 17v4M3 10h4M3 14h4M17 10h4M17 14h4',
    keyboard: 'M4.5 5.5h15A2.5 2.5 0 0 1 22 8v8a2.5 2.5 0 0 1-2.5 2.5h-15A2.5 2.5 0 0 1 2 16V8a2.5 2.5 0 0 1 2.5-2.5zM6 9.5h.01M10 9.5h.01M14 9.5h.01M18 9.5h.01M7.5 14.5h9',
    keyboardoff: 'M4.5 3h15A2.5 2.5 0 0 1 22 5.5v6a2.5 2.5 0 0 1-2.5 2.5h-15A2.5 2.5 0 0 1 2 11.5v-6A2.5 2.5 0 0 1 4.5 3zM6 6.75h.01M10 6.75h.01M14 6.75h.01M18 6.75h.01M8 10.5h8M8.5 17.5L12 21l3.5-3.5',
    mouse: 'M12 3a6 6 0 0 1 6 6v6a6 6 0 0 1-12 0V9a6 6 0 0 1 6-6zM12 7v3',
    fullscreen: 'M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5',
    file: 'M6 3h8l4 4v14H6zM14 3v4h4',
    image: 'M4 5h16v14H4zM4 16l5-5 4 4 2-2 5 5M15.5 9.5h.01',
    home: 'M4 11l8-7 8 7v9h-5v-6h-6v6H4z',
    eye: 'M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12zM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z',
    copy: 'M8 8h12v12H8zM4 16V4h12',
    edit: 'M4 20h4L19 9l-4-4L4 16zM13.5 6.5l4 4',
    shield: 'M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z',
    music: 'M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z',
    signal: 'M4 20v-3M9 20v-7M14 20V9M19 20V4',
    send: 'M4.5 4.5L20 12 4.5 19.5 7 12zM7 12h6',
    move: 'M4 12h11M11 7.5l4.5 4.5-4.5 4.5M19.5 5v14',
    drive: 'M3.5 13.5L6 6h12l2.5 7.5V18h-17zM3.5 13.5h17M16.5 15.75h.01',
    moon: 'M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z',
    game: 'M7.5 8h9a4.5 4.5 0 0 1 4.4 5.5l-.8 3.4a2.3 2.3 0 0 1-4 .9L14.5 16h-5l-1.6 1.8a2.3 2.3 0 0 1-4-.9l-.8-3.4A4.5 4.5 0 0 1 7.5 8zM8 10.5v3M6.5 12h3M15.5 11.5h.01M17.5 13.5h.01',
    clock: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7.5V12l3 2',
    chat: 'M4.5 5h15A1.5 1.5 0 0 1 21 6.5v9a1.5 1.5 0 0 1-1.5 1.5H10l-5 4v-4h-.5A1.5 1.5 0 0 1 3 15.5v-9A1.5 1.5 0 0 1 4.5 5z',
    now: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 12l4-4M12 12h.01',
    snow: 'M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6-9M9.5 4.5L12 7l2.5-2.5M9.5 19.5L12 17l2.5 2.5M17.25 6.09L16.33 9.5l3.42.92M6.75 6.09L7.67 9.5l-3.42.92M17.25 17.91l-.92-3.41 3.42-.92M6.75 17.91l.92-3.41-3.42-.92',
    info: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 11v6M12 7.5h.01',
    window: 'M5.5 4.5h13A1.5 1.5 0 0 1 20 6v12a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18V6a1.5 1.5 0 0 1 1.5-1.5zM4 9h16M7 6.8h.01M9.8 6.8h.01',
    minimize: 'M6 17h12',
    zoomout: 'M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM15.5 15.5L20 20M8 10.5h5',
    zoom: 'M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM15.5 15.5L20 20M10.5 8v5M8 10.5h5',
    camera: 'M3 8.5A1.5 1.5 0 0 1 4.5 7H7l1.5-2h7L17 7h2.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5zM12 9.5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7z',
    globe: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM3.5 12h17M12 3a13.5 13.5 0 0 1 3.5 9 13.5 13.5 0 0 1-3.5 9 13.5 13.5 0 0 1-3.5-9A13.5 13.5 0 0 1 12 3z',
    bolt: 'M13 2L4 14h7l-1 8 9-12h-7z',
    book: 'M4 5.5A2.5 2.5 0 0 1 6.5 3H20v17H6.5A2.5 2.5 0 0 0 4 22zM4 19.5A2.5 2.5 0 0 1 6.5 17H20',
    undo: 'M8 5L3.5 9.5 8 14M3.5 9.5H15a5 5 0 0 1 0 10h-4',
    redo: 'M16 5l4.5 4.5L16 14M20.5 9.5H9a5 5 0 0 0 0 10h4',
    cut: 'M7 15a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM17 15a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM8.5 15.5L16 4M15.5 15.5L8 4',
    paste: 'M9 5H7a1.5 1.5 0 0 0-1.5 1.5v13A1.5 1.5 0 0 0 7 21h10a1.5 1.5 0 0 0 1.5-1.5v-13A1.5 1.5 0 0 0 17 5h-2M9 3h6v4H9zM9 11.5h6M9 15.5h4',
    switch: 'M4 8h13M13.5 4.5L17 8l-3.5 3.5M20 16H7M10.5 12.5L7 16l3.5 3.5',
    win: 'M4.8 4.8h5v5h-5zM14.2 4.8h5v5h-5zM4.8 14.2h5v5h-5zM14.2 14.2h5v5h-5z',
    // the mouse with the button to press filled in: left, right, wheel
    lclick: 'M12 2.5v8H5.5V9A6.5 6.5 0 0 1 12 2.5zM12 2.5A6.5 6.5 0 0 1 18.5 9v6a6.5 6.5 0 0 1-13 0V9A6.5 6.5 0 0 1 12 2.5zM5.5 10.5h13',
    rclick: 'M12 2.5v8h6.5V9A6.5 6.5 0 0 0 12 2.5zM12 2.5A6.5 6.5 0 0 1 18.5 9v6a6.5 6.5 0 0 1-13 0V9A6.5 6.5 0 0 1 12 2.5zM5.5 10.5h13',
    mclick: 'M12 6.2a1.3 1.3 0 0 1 1.3 1.3v3a1.3 1.3 0 0 1-2.6 0v-3A1.3 1.3 0 0 1 12 6.2zM12 2.5A6.5 6.5 0 0 1 18.5 9v6a6.5 6.5 0 0 1-13 0V9A6.5 6.5 0 0 1 12 2.5z',
    // a closed hand, as the pointer that drags
    drag: 'M7 13V9.2a1.5 1.5 0 0 1 3 0V7.7a1.5 1.5 0 0 1 3 0v.4a1.5 1.5 0 0 1 3 0v1.3a1.5 1.5 0 0 1 3 0V15a6 6 0 0 1-6 6h-1.3a6 6 0 0 1-5-2.7l-2.4-3.6A1.55 1.55 0 0 1 7 13zM10 9.2v2.3M13 8.1v3.4M16 9.4v2.1',
    // an arrow into the PC, an arrow into the phone
    topc: 'M8.3 5H4.5A1.5 1.5 0 0 0 3 6.5v8A1.5 1.5 0 0 0 4.5 16h15a1.5 1.5 0 0 0 1.5-1.5v-8A1.5 1.5 0 0 0 19.5 5h-3.8M12 2.5v9.3M8.8 8.6L12 11.8l3.2-3.2M12 16v4M8.5 20h7',
    tophone: 'M8.6 4H8a1.5 1.5 0 0 0-1.5 1.5V20A1.5 1.5 0 0 0 8 21.5h8a1.5 1.5 0 0 0 1.5-1.5V5.5A1.5 1.5 0 0 0 16 4h-.6M12 2v10.8M8.8 9.6l3.2 3.2 3.2-3.2M10.8 18.2h2.4',
    shot: 'M12 8.5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7zM4 8.5V6a2 2 0 0 1 2-2h2.5M15.5 4H18a2 2 0 0 1 2 2v2.5M20 15.5V18a2 2 0 0 1-2 2h-2.5M8.5 20H6a2 2 0 0 1-2-2v-2.5',
    link: 'M10 14a4 4 0 0 0 5.7 0l3.1-3.1a4 4 0 0 0-5.7-5.7l-1.3 1.3M14 10a4 4 0 0 0-5.7 0l-3.1 3.1a4 4 0 0 0 5.7 5.7l1.3-1.3',
    winclose: 'M5.5 4.5h13A1.5 1.5 0 0 1 20 6v12a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18V6a1.5 1.5 0 0 1 1.5-1.5zM4 8.5h16M10 12l4 4M14 12l-4 4',
    snapl: 'M4 5h8v14H4zM4 5h16v14H4z',
    snapr: 'M12 5h8v14h-8zM4 5h16v14H4z',
    taskview: 'M7 6h10v12H7zM3.5 8.5v7M20.5 8.5v7',
    pulse: 'M3 12.5h4l2.5-7 5 13 2.5-6h4',
    save: 'M5.5 4H16l4 4v10.5a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18.5v-13A1.5 1.5 0 0 1 5.5 4zM8 4v4.5h6.5V4M7.5 20v-6h9v6',
    selectall: 'M8.5 8.5h7v7h-7zM4 7V5.5A1.5 1.5 0 0 1 5.5 4H7M10.5 4h3M17 4h1.5A1.5 1.5 0 0 1 20 5.5V7M20 10.5v3M20 17v1.5a1.5 1.5 0 0 1-1.5 1.5H17M13.5 20h-3M7 20H5.5A1.5 1.5 0 0 1 4 18.5V17M4 13.5v-3',
    smile: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM8.3 14a4.3 4.3 0 0 0 7.4 0M9 10h.01M15 10h.01',
    keyup: 'M5.5 12.5h13A1.5 1.5 0 0 1 20 14v5a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 19v-5a1.5 1.5 0 0 1 1.5-1.5zM12 9.5V3M8.8 6.2L12 3l3.2 3.2',
    voldown: 'M4 9h4l5-4v14l-5-4H4zM16.5 12h5',
    volup: 'M4 9h4l5-4v14l-5-4H4zM16.5 12h5M19 9.5v5',
    enter: 'M19 5.5V11a3 3 0 0 1-3 3H5M9 10l-4 4 4 4',
    backspace: 'M9 5.5h10A1.5 1.5 0 0 1 20.5 7v10a1.5 1.5 0 0 1-1.5 1.5H9L3 12zM12 9.5l5 5M17 9.5l-5 5',
    space: 'M4 10v4.5h16V10',
    aup: 'M12 19V5M6 11l6-6 6 6',
    adown: 'M12 5v14M6 13l6 6 6-6',
    aleft: 'M19 12H5M11 6l-6 6 6 6',
    aright: 'M5 12h14M13 6l6 6-6 6',
    briefcase: 'M3 8.5A1.5 1.5 0 0 1 4.5 7h15A1.5 1.5 0 0 1 21 8.5v10a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18.5zM8.5 7V5a1.5 1.5 0 0 1 1.5-1.5h4A1.5 1.5 0 0 1 15.5 5v2',
  }
  // glass fill under the stroke: whole shape, or only its first subpath where the rest are open arcs
  const WHOLE = new Set(['apps', 'folder', 'ai', 'tools', 'bell', 'settings', 'play', 'stop', 'next', 'prev', 'trash', 'search', 'terminal', 'cpu',
    'keyboard', 'keyboardoff', 'mouse', 'file', 'home', 'eye', 'edit', 'shield', 'send', 'info', 'moon', 'bolt', 'win', 'call', 'hangup'])
  const FIRST = new Set(['drive', 'dashboard', 'desktop', 'lock', 'volume', 'mute', 'image', 'copy', 'camera', 'globe', 'book', 'briefcase', 'lclick', 'rclick', 'mclick',
    'drag', 'paste', 'topc', 'tophone', 'shot', 'window', 'winclose', 'snapl', 'snapr', 'taskview', 'save', 'selectall', 'smile', 'keyup', 'voldown', 'volup', 'backspace', 'mic', 'zoom', 'zoomout'])
  // the part that tells one from the other, filled: which button of the mouse, which half of the screen
  const SOLID = new Set(['lclick', 'rclick', 'mclick', 'snapl', 'snapr', 'win'])
</script>

<script lang="ts">
  import { reduce } from './motion'
  import { cubicOut } from 'svelte/easing'
  let { name, size = 22, stroke = 1.8 }: { name: string; size?: number; stroke?: number } = $props()
  const id = $props.id()
  const d = $derived(P[name] ?? P.info)
  // one glyph turning into another in the same place (play and pause, sound and mute): the old one shrinks away while the new one grows. Not when the icon first appears
  const swap = (_: Element, { duration = 260 } = {}) => ({ duration: reduce ? 0 : duration, easing: cubicOut, css: (t: number) => `opacity: ${t}; scale: ${0.4 + 0.6 * t}` })
  const fill = $derived(WHOLE.has(name) ? d : FIRST.has(name) ? d.split(/(?=M)/)[0] : '')
</script>

<svg class="i" data-i={name} width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width={name === 'more' ? 3.2 : stroke}
  stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
  {#key name}<g in:swap out:swap={{ duration: 180 }}>
  {#if fill}
    <defs><linearGradient id="g{id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="currentColor" style="stop-opacity:var(--g1, .3)" /><stop offset="1" stop-color="currentColor" style="stop-opacity:var(--g2, .08)" /></linearGradient></defs>
    <path d={fill} fill={SOLID.has(name) ? 'currentColor' : `url(#g${id})`} fill-rule="evenodd" stroke="none" />
  {/if}
  <path d={d} />
  </g>{/key}
</svg>

<style>
  g { transform-box: view-box; transform-origin: 50% 50%; }
</style>
