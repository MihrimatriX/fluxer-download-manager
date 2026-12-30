(() => {
  'use strict';

  const root = document.documentElement;
  const schemeMeta = document.querySelector('meta[name="color-scheme"]');
  const darkMQ = window.matchMedia('(prefers-color-scheme: dark)');
  const reducedMotionMQ = window.matchMedia('(prefers-reduced-motion: reduce)');

  const getLang = () => (root.dataset.lang === 'en' ? 'en' : 'tr');

  /* ===== 1. Color Scheme Toggle (two-state override + automatic revert to system) ===== */
  function readStoredScheme() {
    try {
      const v = localStorage.getItem('color-scheme');
      return v === 'light' || v === 'dark' ? v : null;
    } catch {
      return null;
    }
  }

  function applySchemeMeta(stored) {
    if (schemeMeta) {
      schemeMeta.content = stored || 'light dark';
    }
  }

  const themeToggle = document.getElementById('theme-toggle');
  if (themeToggle) {
    themeToggle.addEventListener('click', () => {
      const system = darkMQ.matches ? 'dark' : 'light';
      const rendered = readStoredScheme() || system;
      const target = rendered === 'dark' ? 'light' : 'dark';

      if (target === system) {
        try { localStorage.removeItem('color-scheme'); } catch {}
        applySchemeMeta(null);
      } else {
        try { localStorage.setItem('color-scheme', target); } catch {}
        applySchemeMeta(target);
      }
    });
  }

  window.addEventListener('storage', (e) => {
    if (e.key === 'color-scheme') {
      applySchemeMeta(readStoredScheme());
    } else if (e.key === 'lang' && (e.newValue === 'tr' || e.newValue === 'en')) {
      setLang(e.newValue);
    }
  });

  /* ===== 2. Language Switcher ===== */
  const langBtn = document.getElementById('lang-toggle');
  let releaseData = null;

  function setLang(lang) {
    const l = lang === 'en' ? 'en' : 'tr';
    root.lang = root.dataset.lang = l;
    if (langBtn) {
      langBtn.textContent = l === 'tr' ? 'EN' : 'TR';
      langBtn.setAttribute('aria-label', l === 'tr' ? 'Switch to English' : 'Türkçeye geç');
    }
    document.title = l === 'tr'
      ? 'Fluxer — Windows için yüksek hızlı indirme yöneticisi'
      : 'Fluxer — High-speed download manager for Windows';

    renderReleaseMeta();
    renderProfileLimits();
    renderSimToggleLabel();
    renderSimLog();
    renderToastStatus();
    renderBatchExpansion();
  }

  if (langBtn) {
    langBtn.addEventListener('click', () => {
      const next = getLang() === 'tr' ? 'en' : 'tr';
      setLang(next);
      try { localStorage.setItem('lang', next); } catch {}
    });
  }

  /* ===== 3. Live GitHub Release & Stars Fetch ===== */
  function renderReleaseMeta() {
    if (!releaseData) return;
    const l = getLang();
    const verTag = document.getElementById('ver-tag');
    if (verTag && releaseData.tag) {
      verTag.textContent = releaseData.tag;
      verTag.hidden = false;
    }

    const heroMeta = document.getElementById('hero-meta');
    if (heroMeta && releaseData.tag) {
      const sizeStr = releaseData.sizeMb
        ? `${releaseData.sizeMb.toLocaleString(l, { maximumFractionDigits: 1 })} MB`
        : '';
      const parts = l === 'tr'
        ? [releaseData.tag, sizeStr, 'Windows 10/11 x64', 'Yönetici izni istemez', 'Taşınabilir mod']
        : [releaseData.tag, sizeStr, 'Windows 10/11 x64', 'No admin rights', 'Portable mode'];
      heroMeta.textContent = parts.filter(Boolean).join(' · ');
    }

    const closingMeta = document.getElementById('closing-meta');
    if (closingMeta && releaseData.tag) {
      const dateStr = releaseData.date
        ? new Date(releaseData.date).toLocaleDateString(l === 'tr' ? 'tr-TR' : 'en-US', { year: 'numeric', month: 'short', day: 'numeric' })
        : '';
      closingMeta.textContent = l === 'tr'
        ? `Son sürüm ${releaseData.tag}${dateStr ? ` (${dateStr})` : ''} · MIT Lisansı`
        : `Latest release ${releaseData.tag}${dateStr ? ` (${dateStr})` : ''} · MIT License`;
    }
  }

  fetch('https://api.github.com/repos/MihrimatriX/fluxer-download-manager/releases/latest')
    .then((r) => (r.ok ? r.json() : null))
    .then((json) => {
      if (!json || !json.tag_name) return;
      const setup = Array.isArray(json.assets)
        ? json.assets.find((a) => /Fluxer-win-Setup\.exe$/i.test(a.name))
        : null;
      releaseData = {
        tag: json.tag_name,
        date: json.published_at || null,
        sizeMb: setup && setup.size ? setup.size / (1024 * 1024) : null,
      };
      renderReleaseMeta();
    })
    .catch(() => {});

  fetch('https://api.github.com/repos/MihrimatriX/fluxer-download-manager')
    .then((r) => (r.ok ? r.json() : null))
    .then((json) => {
      const el = document.getElementById('star-count');
      if (el && json && typeof json.stargazers_count === 'number' && json.stargazers_count > 0) {
        el.textContent = `★ ${json.stargazers_count}`;
        el.hidden = false;
      }
    })
    .catch(() => {});

  /* ===== 4. Hero Fullscreen Lightbox Dialog ===== */
  const lightbox = document.getElementById('window-lightbox');
  const inspectBtn = document.getElementById('inspect-window-btn');
  if (lightbox && inspectBtn) {
    inspectBtn.addEventListener('click', () => lightbox.showModal());
    lightbox.addEventListener('click', (e) => {
      if (e.target === lightbox) lightbox.close();
    });
  }

  /* ===== 5. Interactive Dynamic Segment Engine Simulator ===== */
  const PROFILES = [
    {
      capMbps: Infinity,
      tr: 'Sınırsız · Hız sınırı yok · Aynı anda 5 indirme',
      en: 'Unlimited · No speed cap · 5 concurrent downloads',
    },
    {
      capMbps: 10,
      tr: 'Dengeli · ↓ 10 MB/s, ↑ 1 MB/s · Aynı anda 3 indirme',
      en: 'Balanced · ↓ 10 MB/s, ↑ 1 MB/s · 3 concurrent downloads',
    },
    {
      capMbps: 2,
      tr: 'Arka plan · ↓ 2 MB/s, ↑ 200 KB/s · Tek indirme',
      en: 'Background · ↓ 2 MB/s, ↑ 200 KB/s · 1 download at a time',
    },
  ];

  const FILE_SIZE_MB = 6144; // 6.0 GB ISO
  const BASE_PER_LANE_MBPS = 7.8;

  const simBar = document.getElementById('sim-bar');
  const simPct = document.getElementById('sim-pct');
  const simSpeed = document.getElementById('sim-speed');
  const simConns = document.getElementById('sim-conns');
  const simSteals = document.getElementById('sim-steals');
  const simEta = document.getElementById('sim-eta');
  const sparkNow = document.getElementById('spark-now');
  const sparkPeak = document.getElementById('spark-peak');
  const sparkCap = document.getElementById('spark-cap');
  const sparkLine = document.getElementById('spark-line');
  const sparkArea = document.getElementById('spark-area');
  const simLogText = document.getElementById('sim-log-text');
  const simToggleBtn = document.getElementById('sim-toggle-btn');
  const simToggleLabel = document.getElementById('sim-toggle-label');
  const simDropBtn = document.getElementById('sim-drop-btn');
  const simResetBtn = document.getElementById('sim-reset-btn');
  const profileLimitsEl = document.getElementById('profile-limits');
  const laneBtns = [...document.querySelectorAll('#lane-selector button')];
  const profileBtns = [...document.querySelectorAll('#profile-selector button')];

  let laneCount = 8;
  let profileIdx = 0;
  let simRunning = !reducedMotionMQ.matches;
  let segs = [];
  let stealCount = 0;
  let holdUntil = 0;
  let peakMbps = 0;
  let speedHistory = new Array(48).fill(0);
  let lastLog = { type: 'start', a: 8 };

  function renderProfileLimits() {
    if (!profileLimitsEl) return;
    profileLimitsEl.textContent = PROFILES[profileIdx][getLang()];
    if (sparkCap) {
      const cap = PROFILES[profileIdx].capMbps;
      sparkCap.textContent = Number.isFinite(cap)
        ? `Cap: ${cap} MB/s`
        : (getLang() === 'tr' ? 'Sınır: ∞' : 'Cap: ∞');
    }
  }

  function renderSimToggleLabel() {
    if (!simToggleLabel) return;
    const l = getLang();
    simToggleLabel.textContent = simRunning
      ? (l === 'tr' ? 'Duraklat' : 'Pause')
      : (l === 'tr' ? 'Sürdür' : 'Resume');
  }

  function setSimLog(type, a = '', b = '') {
    lastLog = { type, a, b };
    renderSimLog();
  }

  function renderSimLog() {
    if (!simLogText) return;
    const l = getLang();
    const { type, a, b } = lastLog;
    const messages = {
      start: l === 'tr'
        ? `${a} paralel HTTP Range kanalı başlatıldı.`
        : `Opened ${a} parallel HTTP Range lanes.`,
      steal: l === 'tr'
        ? `İş çalma #${a}: boşalan kanal kalan en büyük bloğun arka yarısını devraldı.`
        : `Work-steal #${a}: idle lane split the largest remaining range in half.`,
      drop: l === 'tr'
        ? `Kanal #${a} koptu — ilerleme diske kaydedildi, kalan aralık yeniden devralındı.`
        : `Lane #${a} dropped — bytes saved to disk, remainder resumed automatically.`,
      done: l === 'tr'
        ? `Tamamlandı (${a} iş çalma). ETag ve dosya boyutu doğrulandı.`
        : `Completed (${a} work-steals). ETag and file size verified.`,
      profile: l === 'tr'
        ? `Hız profili değiştirildi: ${b}.`
        : `Speed profile switched: ${b}.`,
    };
    simLogText.textContent = messages[type] || '';
  }

  function createSeg(s, e, stolen = false) {
    const el = document.createElement('div');
    el.className = stolen ? 'sim-seg live stolen' : 'sim-seg live';
    simBar.append(el);
    return {
      s,
      p: s,
      e,
      weight: 0.65 + Math.random() * 0.75,
      droppedUntil: 0,
      recovered: false,
      el,
    };
  }

  function resetSim(prefill = true) {
    if (!simBar) return;
    simBar.replaceChildren();
    segs = Array.from({ length: laneCount }, (_, i) => createSeg(i / laneCount, (i + 1) / laneCount, false));
    stealCount = 0;
    peakMbps = 0;
    holdUntil = 0;
    speedHistory = new Array(48).fill(0);
    setSimLog('start', laneCount);

    if (prefill) {
      const preSteps = reducedMotionMQ.matches ? 28 : 14;
      for (let i = 0; i < preSteps; i++) stepSim(0.08, 0);
    }
    drawSim();
  }

  function computeAggregateMbps(nowMs) {
    const active = segs.filter((g) => g.p < g.e && g.droppedUntil <= nowMs);
    if (!active.length) return 0;
    const raw = active.reduce((sum, g) => sum + BASE_PER_LANE_MBPS * g.weight, 0);
    const cap = PROFILES[profileIdx].capMbps;
    return Math.min(raw, cap);
  }

  function stepSim(dt, nowMs) {
    const active = segs.filter((g) => g.p < g.e && g.droppedUntil <= nowMs);
    const cap = PROFILES[profileIdx].capMbps;
    const rawTotal = active.reduce((sum, g) => sum + BASE_PER_LANE_MBPS * g.weight, 0);
    const scale = rawTotal > 0 ? Math.min(1, cap / rawTotal) : 1;

    // Visual timescale: ~25x faster than a 6 GB download so visitors see steals smoothly
    const visualFactor = 26;

    for (const g of segs) {
      if (g.p >= g.e) continue;
      if (g.droppedUntil > nowMs) {
        g.el.classList.add('dropped');
        g.el.classList.remove('live');
        continue;
      }
      if (g.el.classList.contains('dropped')) {
        g.el.classList.remove('dropped');
        g.el.classList.add('live');
        g.recovered = true;
      }

      const mbps = BASE_PER_LANE_MBPS * g.weight * scale * (0.88 + Math.random() * 0.24);
      const fracDelta = (mbps * dt * visualFactor) / FILE_SIZE_MB;
      g.p = Math.min(g.e, g.p + fracDelta);

      if (g.p >= g.e) {
        g.el.classList.remove('live', 'dropped');
        g.el.classList.add('done');

        // Dynamic work-stealing: find largest remaining chunk and bisect it
        const donor = segs
          .filter((d) => d.p < d.e && d.droppedUntil <= nowMs)
          .sort((a, b) => (b.e - b.p) - (a.e - a.p))[0];

        if (donor && donor.e - donor.p > 0.025 && laneCount > 1) {
          const mid = (donor.p + donor.e) / 2;
          const origEnd = donor.e;
          donor.e = mid;
          segs.push(createSeg(mid, origEnd, true));
          stealCount++;
          setSimLog('steal', stealCount);
        }
      }
    }

    const totalMbps = computeAggregateMbps(nowMs);
    if (totalMbps > peakMbps) peakMbps = totalMbps;
    speedHistory.push(totalMbps);
    if (speedHistory.length > 48) speedHistory.shift();
  }

  function drawSim() {
    if (!simBar) return;
    const nowMs = performance.now();
    const l = getLang();
    let done = 0;
    let live = 0;

    for (const g of segs) {
      g.el.style.left = `${g.s * 100}%`;
      g.el.style.width = `${Math.max(0, g.p - g.s) * 100}%`;
      done += g.p - g.s;
      if (g.p < g.e && g.droppedUntil <= nowMs) live++;
    }

    const mbps = computeAggregateMbps(nowMs);
    const fmt1 = (n) => n.toLocaleString(l, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
    const pctNum = Math.min(100, Math.round(done * 100));

    simPct.textContent = `${pctNum}%`;
    simSpeed.textContent = `${fmt1(mbps)} MB/s`;
    simConns.textContent = `${live} / ${laneCount}`;
    simSteals.textContent = String(stealCount);

    const remainingMb = Math.max(0, (1 - done) * FILE_SIZE_MB);
    if (done >= 0.999) {
      simEta.textContent = l === 'tr' ? 'Bitti' : 'Done';
    } else if (mbps > 0.1) {
      const secs = Math.round(remainingMb / mbps);
      const m = Math.floor(secs / 60);
      const s = secs % 60;
      simEta.textContent = m > 0
        ? (l === 'tr' ? `${m} dk ${s} sn` : `${m}m ${s}s`)
        : (l === 'tr' ? `${s} sn` : `${s}s`);
    } else {
      simEta.textContent = '—';
    }

    // Sparkline SVG
    sparkNow.textContent = `${fmt1(mbps)} MB/s`;
    sparkPeak.textContent = `${l === 'tr' ? 'Zirve' : 'Peak'}: ${fmt1(peakMbps)} MB/s`;
    const maxScale = Math.max(12, peakMbps * 1.15);
    const pts = speedHistory.map((v, idx) => {
      const x = (idx / (speedHistory.length - 1)) * 240;
      const y = 72 - Math.min(1, v / maxScale) * 64;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    });
    const lineStr = pts.join(' ');
    sparkLine.setAttribute('points', lineStr);
    sparkArea.setAttribute('points', `0,74 ${lineStr} 240,74`);
  }

  laneBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      laneCount = Number(btn.dataset.lanes);
      laneBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
      resetSim(true);
    });
  });

  profileBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      profileIdx = Number(btn.dataset.profile);
      profileBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
      renderProfileLimits();
      setSimLog('profile', '', PROFILES[profileIdx][getLang()].split('·')[0].trim());
      drawSim();
    });
  });

  if (simToggleBtn) {
    simToggleBtn.addEventListener('click', () => {
      simRunning = !simRunning;
      renderSimToggleLabel();
    });
  }

  if (simResetBtn) {
    simResetBtn.addEventListener('click', () => resetSim(false));
  }

  if (simDropBtn) {
    simDropBtn.addEventListener('click', () => {
      const nowMs = performance.now();
      const target = segs.find((g) => g.p < g.e && g.droppedUntil <= nowMs);
      if (!target) {
        resetSim(true);
        return;
      }
      target.droppedUntil = nowMs + 1100;
      target.el.classList.add('dropped');
      target.el.classList.remove('live');
      const idx = segs.indexOf(target) + 1;
      setSimLog('drop', idx);

      // If more than 1 lane, another lane can immediately help split the stalled range
      if (laneCount > 1 && target.e - target.p > 0.04) {
        const mid = (target.p + target.e) / 2;
        const origEnd = target.e;
        target.e = mid;
        segs.push(createSeg(mid, origEnd, true));
        stealCount++;
      }
      drawSim();
    });
  }

  resetSim(true);
  let lastFrame = performance.now();
  let sampleAccum = 0;

  function simLoop(now) {
    const dt = Math.min(0.1, (now - lastFrame) / 1000);
    lastFrame = now;

    if (simRunning && now > holdUntil) {
      if (segs.every((g) => g.p >= g.e)) {
        setSimLog('done', stealCount);
        holdUntil = now + 2800;
        drawSim();
        setTimeout(() => {
          if (simRunning) resetSim(false);
        }, 2750);
      } else {
        sampleAccum += dt;
        if (sampleAccum >= 0.055) {
          stepSim(sampleAccum, now);
          sampleAccum = 0;
          drawSim();
        }
      }
    }
    requestAnimationFrame(simLoop);
  }
  requestAnimationFrame(simLoop);

  /* ===== 6. Accessible Protocol Tabs (with hidden="until-found" & beforematch) ===== */
  const tablist = document.querySelector('.tablist');
  const tabs = [...document.querySelectorAll('.tablist [role="tab"]')];
  const panels = [...document.querySelectorAll('.tabpanels > [role="tabpanel"]')];

  function selectTab(index, shouldFocus = false) {
    tabs.forEach((tab, i) => {
      const active = i === index;
      tab.setAttribute('aria-selected', String(active));
      tab.tabIndex = active ? 0 : -1;
      if (active && shouldFocus) {
        tab.focus();
        tab.scrollIntoView({ block: 'nearest', inline: 'nearest' });
      }
    });
    panels.forEach((panel, i) => {
      const active = i === index;
      if (active) {
        panel.removeAttribute('hidden');
        panel.tabIndex = 0;
      } else {
        panel.hidden = 'until-found';
        panel.removeAttribute('tabindex');
      }
    });
  }

  tabs.forEach((tab, idx) => {
    tab.addEventListener('click', () => selectTab(idx, false));
  });

  if (tablist) {
    tablist.addEventListener('keydown', (e) => {
      const current = tabs.indexOf(document.activeElement);
      if (current === -1) return;
      let next = null;
      if (e.key === 'ArrowRight') next = (current + 1) % tabs.length;
      else if (e.key === 'ArrowLeft') next = (current - 1 + tabs.length) % tabs.length;
      else if (e.key === 'Home') next = 0;
      else if (e.key === 'End') next = tabs.length - 1;
      if (next !== null) {
        e.preventDefault();
        selectTab(next, true);
      }
    });
  }

  panels.forEach((panel, idx) => {
    panel.addEventListener('beforematch', () => selectTab(idx, false));
  });

  /* ===== 7. Extension View Switcher & 3-Second Countdown Toast Demo ===== */
  const extBtns = [...document.querySelectorAll('#ext-view-toggle button')];
  const extImgs = [...document.querySelectorAll('#ext-frame img')];
  extBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      const view = btn.dataset.ext;
      extBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
      extImgs.forEach((img) => {
        img.hidden = img.dataset.extImg !== view;
      });
    });
  });

  const toastEl = document.getElementById('capture-toast');
  const toastFill = document.getElementById('toast-fill');
  const toastStatus = document.getElementById('toast-status');
  const toastAction = document.getElementById('toast-action');
  let toastSec = 3.0;
  let toastState = 'counting'; // counting | paused | kept | sent

  function renderToastStatus() {
    if (!toastStatus || !toastAction) return;
    const l = getLang();
    if (toastState === 'kept') {
      toastStatus.textContent = l === 'tr' ? 'Tarayıcıda bırakıldı.' : 'Kept in browser.';
      toastAction.textContent = l === 'tr' ? 'Tekrar dene' : 'Replay';
    } else if (toastState === 'sent') {
      toastStatus.textContent = l === 'tr' ? 'Fluxer’a aktarıldı (8 bağlantı).' : 'Handed off to Fluxer (8 lanes).';
      toastAction.textContent = l === 'tr' ? 'Tekrar dene' : 'Replay';
    } else if (toastState === 'paused') {
      toastStatus.textContent = l === 'tr'
        ? `Geri sayım duraklatıldı (${toastSec.toFixed(1)} sn)`
        : `Countdown paused (${toastSec.toFixed(1)}s)`;
      toastAction.textContent = l === 'tr' ? 'Tarayıcıda bırak' : 'Keep in browser';
    } else {
      toastStatus.textContent = l === 'tr'
        ? `${toastSec.toFixed(1)} sn · duraklatmak için üzerine gel`
        : `${toastSec.toFixed(1)}s · hover to pause`;
      toastAction.textContent = l === 'tr' ? 'Tarayıcıda bırak' : 'Keep in browser';
    }
  }

  if (toastEl && toastFill && toastAction) {
    toastEl.addEventListener('pointerenter', () => {
      if (toastState === 'counting') {
        toastState = 'paused';
        renderToastStatus();
      }
    });
    toastEl.addEventListener('pointerleave', () => {
      if (toastState === 'paused') {
        toastState = 'counting';
        renderToastStatus();
      }
    });
    toastAction.addEventListener('click', () => {
      if (toastState === 'kept' || toastState === 'sent') {
        toastSec = 3.0;
        toastState = 'counting';
      } else {
        toastState = 'kept';
        toastSec = 0;
      }
      toastFill.style.transform = `scaleX(${Math.max(0, toastSec / 3)})`;
      renderToastStatus();
    });

    if (!reducedMotionMQ.matches) {
      setInterval(() => {
        if (toastState === 'counting') {
          toastSec = Math.max(0, toastSec - 0.1);
          toastFill.style.transform = `scaleX(${toastSec / 3})`;
          if (toastSec <= 0) {
            toastState = 'sent';
            setTimeout(() => {
              if (toastState === 'sent') {
                toastSec = 3.0;
                toastState = 'counting';
                toastFill.style.transform = 'scaleX(1)';
                renderToastStatus();
              }
            }, 2400);
          }
          renderToastStatus();
        }
      }, 100);
    } else {
      toastSec = 1.8;
      toastState = 'paused';
      toastFill.style.transform = 'scaleX(0.6)';
    }
  }

  /* ===== 8. BitTorrent Piece Map Visual ===== */
  const pieceMap = document.getElementById('piece-map');
  const torPiecesEl = document.getElementById('tor-pieces');
  if (pieceMap) {
    const TOTAL = 192;
    const states = Array.from({ length: TOTAL }, (_, i) => {
      const seed = (i * 37 + 13) % 100;
      if (seed < 74) return 'have';
      if (seed < 81) return 'active';
      if (seed < 90) return 'pending';
      return '';
    });
    const cells = states.map((st) => {
      const d = document.createElement('div');
      d.className = st ? `piece-cell ${st}` : 'piece-cell';
      pieceMap.append(d);
      return d;
    });

    const updatePieceCount = () => {
      if (!torPiecesEl) return;
      const have = states.filter((s) => s === 'have').length;
      torPiecesEl.textContent = `${have} / ${TOTAL}`;
    };
    updatePieceCount();

    if (!reducedMotionMQ.matches) {
      setInterval(() => {
        const activeIdx = states.findIndex((s) => s === 'active');
        if (activeIdx !== -1) {
          states[activeIdx] = 'have';
          cells[activeIdx].className = 'piece-cell have';
        }
        const nextIdx = states.findIndex((s) => s === 'pending' || s === '');
        if (nextIdx !== -1) {
          states[nextIdx] = 'active';
          cells[nextIdx].className = 'piece-cell active';
        } else {
          // Reset a clean wave when complete
          for (let i = 0; i < TOTAL; i++) {
            const seed = (i * 37 + 13) % 100;
            states[i] = seed < 72 ? 'have' : seed < 80 ? 'active' : seed < 90 ? 'pending' : '';
            cells[i].className = states[i] ? `piece-cell ${states[i]}` : 'piece-cell';
          }
        }
        updatePieceCount();
      }, 650);
    }
  }

  /* ===== 9. Video Format Picker Interactive Selection ===== */
  const videoBtns = [...document.querySelectorAll('#video-formats button')];
  videoBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      videoBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
    });
  });

  /* ===== 10. Power Tools Switcher & Live Batch Pattern Expander ===== */
  const CODE_SAMPLES = {
    cli: `# Multi-connection HTTP download directly from PowerShell
fluxer get https://releases.ubuntu.com/24.04/ubuntu-24.04.1-desktop-amd64.iso -c 8

# Or pass a magnet / video URL to the exact same engine
fluxer get "magnet:?xt=urn:btih:..." --dir D:\\Downloads`,
    rpc: `POST http://127.0.0.1:6800/jsonrpc
Authorization: Bearer <fluxer-api-key>
Content-Type: application/json

{
  "jsonrpc": "2.0",
  "id": "ariang-1",
  "method": "aria2.addUri",
  "params": [["https://mirror.example.org/archive.tar.zst"], { "split": "8" }]
}`,
    plugin: `// fluxer-plugin: notify Discord / Home Assistant when a download completes
export const manifest = { name: "notify-webhook", permissions: ["network"] };

export async function onCompleted(item, ctx) {
  if (item.sizeBytes > 100 * 1024 * 1024) {
    await ctx.fetch("https://hooks.local/fluxer", {
      method: "POST",
      body: JSON.stringify({ file: item.fileName, bytes: item.sizeBytes })
    });
  }
}`,
  };

  const powerBtns = [...document.querySelectorAll('#power-mode-toggle button')];
  const powerPre = document.getElementById('power-pre');
  const powerCode = document.getElementById('power-code');
  const batchPreview = document.getElementById('batch-preview');
  const batchInput = document.getElementById('batch-input');
  const batchOut = document.getElementById('batch-out');
  const powerCopyBtn = document.getElementById('power-copy-btn');
  let activeCodeTab = 'cli';

  function renderCodeSample() {
    if (!powerCode || !powerPre || !batchPreview) return;
    if (activeCodeTab === 'batch') {
      powerPre.hidden = true;
      batchPreview.hidden = false;
      renderBatchExpansion();
    } else {
      powerPre.hidden = false;
      batchPreview.hidden = true;
      powerCode.textContent = CODE_SAMPLES[activeCodeTab];
    }
  }

  function renderBatchExpansion() {
    if (!batchInput || !batchOut) return;
    const raw = batchInput.value.trim();
    const l = getLang();
    const match = raw.match(/\[(\d+)-(\d+)\]/);
    batchOut.replaceChildren();

    if (!match) {
      const p = document.createElement('div');
      p.textContent = l === 'tr'
        ? 'Örnek aralık kullan: [001-120]'
        : 'Use a numeric range such as [001-120]';
      batchOut.append(p);
      return;
    }

    const startStr = match[1];
    const endStr = match[2];
    const start = parseInt(startStr, 10);
    const end = parseInt(endStr, 10);
    const width = startStr.length;
    const count = Math.abs(end - start) + 1;
    const step = end >= start ? 1 : -1;

    const head = document.createElement('div');
    head.className = 'batch-count';
    head.textContent = l === 'tr'
      ? `→ ${count} bağlantı oluşturuldu`
      : `→ ${count} URLs expanded`;
    batchOut.append(head);

    const previewCount = Math.min(4, count);
    for (let i = 0; i < previewCount; i++) {
      const val = String(start + i * step).padStart(width, '0');
      const line = document.createElement('div');
      line.textContent = raw.replace(match[0], val);
      batchOut.append(line);
    }
    if (count > 5) {
      const dots = document.createElement('div');
      dots.textContent = '…';
      batchOut.append(dots);
    }
    if (count > 4) {
      const lastVal = String(end).padStart(width, '0');
      const last = document.createElement('div');
      last.textContent = raw.replace(match[0], lastVal);
      batchOut.append(last);
    }
  }

  powerBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      activeCodeTab = btn.dataset.code;
      powerBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
      renderCodeSample();
    });
  });

  if (batchInput) {
    batchInput.addEventListener('input', renderBatchExpansion);
  }

  if (powerCopyBtn) {
    powerCopyBtn.addEventListener('click', () => {
      const text = activeCodeTab === 'batch' ? batchInput.value : CODE_SAMPLES[activeCodeTab];
      copyToClipboard(text, powerCopyBtn);
    });
  }

  renderCodeSample();

  /* ===== 11. Theme Comparator Slider + Presets ===== */
  const compareBox = document.getElementById('compare-box');
  const compareRange = document.getElementById('compare-range');
  const presetBtns = [...document.querySelectorAll('#compare-presets button')];

  function setCompare(val) {
    if (!compareBox || !compareRange) return;
    compareRange.value = String(val);
    compareBox.style.setProperty('--x', `${val}%`);
  }

  if (compareRange) {
    compareRange.addEventListener('input', (e) => setCompare(e.target.value));
  }
  presetBtns.forEach((btn) => {
    btn.addEventListener('click', () => setCompare(btn.dataset.pos));
  });

  /* ===== 12. 24-Hour Speed Schedule Visual & 12-Month Heatmap ===== */
  const timelineBar = document.getElementById('timeline-bar');
  if (timelineBar) {
    // 00:00..23:00 sample schedule: 01-07 Unlimited, 09-18 Balanced, rest Background/Balanced
    const plan = [
      'bal', 'full', 'full', 'full', 'full', 'full', 'full', 'full',
      'bal', 'bg', 'bg', 'bg', 'bg', 'bg', 'bg', 'bg',
      'bg', 'bg', 'bal', 'bal', 'bal', 'bal', 'bal', 'bal',
    ];
    plan.forEach((cls) => {
      const bar = document.createElement('div');
      bar.className = `tl-hour ${cls}`;
      timelineBar.append(bar);
    });
  }

  const heatmap = document.getElementById('heatmap');
  if (heatmap) {
    for (let i = 0; i < 72; i++) {
      const cell = document.createElement('div');
      cell.className = 'hm-cell';
      const v = (i * 29 + (i % 7) * 11) % 13;
      const level = v < 3 ? 0 : v < 6 ? 1 : v < 9 ? 2 : v < 11 ? 3 : 4;
      if (level > 0) cell.dataset.l = String(level);
      heatmap.append(cell);
    }
  }

  /* ===== 13. Install Step 2 Browser Toggle & Copy Buttons ===== */
  const browserBtns = [...document.querySelectorAll('#install-browser-toggle button')];
  const installChromium = document.getElementById('install-chromium');
  const installFirefox = document.getElementById('install-firefox');
  const installExtPath = document.getElementById('install-ext-path');
  const installExtCopy = document.getElementById('install-ext-copy');

  browserBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      const isFx = btn.dataset.browser === 'firefox';
      browserBtns.forEach((b) => b.setAttribute('aria-pressed', String(b === btn)));
      if (installChromium) installChromium.hidden = isFx;
      if (installFirefox) installFirefox.hidden = !isFx;
      const path = isFx
        ? '%LOCALAPPDATA%\\Fluxer\\current\\extension-firefox'
        : '%LOCALAPPDATA%\\Fluxer\\current\\extension';
      if (installExtPath) installExtPath.textContent = path;
      if (installExtCopy) installExtCopy.dataset.copy = path;
    });
  });

  function copyToClipboard(text, btn) {
    if (!navigator.clipboard) return;
    navigator.clipboard.writeText(text).then(() => {
      const prev = btn.innerHTML;
      btn.classList.add('copied');
      btn.textContent = getLang() === 'tr' ? 'Kopyalandı' : 'Copied';
      setTimeout(() => {
        btn.classList.remove('copied');
        btn.innerHTML = prev;
      }, 1600);
    }).catch(() => {});
  }

  document.querySelectorAll('[data-copy]').forEach((btn) => {
    btn.addEventListener('click', () => copyToClipboard(btn.dataset.copy, btn));
  });

  /* ===== Initial Sync ===== */
  setLang(getLang());
})();
