// gg Optimizer — Interactive Frontend Engine
const state = {
  hardware: null,
  analysis: null,
  tweaks: [],
  gameMode: null,
  isAdmin: false,
  selectedCategory: 'Recomendadas',
  searchQuery: '',
  cpuHistory: new Array(28).fill(0),
  ramHistory: new Array(28).fill(0),
  junkItems: [],
  startupItems: [],
  debloatItems: [],
  dnsLoaded: false,
  inputStatus: null,
  gamesList: [],
  gamesLoaded: false,
  gamesFilter: 'installed',
  gamesSearch: '',
  advisorFilter: 'all',
  procModalOpen: false,
  procSortBy: 'ram',
  procSearch: '',
  procList: [],
  procTimer: null,
  pendingModalOpen: false,
  displayStatus: null,
  ufoRunning: false,
  ufoRafId: null,
  servicesStatus: null,
  svcFilter: 'all',
  svcSearch: '',
  profilesData: null,
  driversStatus: null,
  selectedGpuPnpId: '',
  sysDriverCat: 'Todos',
  sysDriverSearch: '',
  dlPollTimer: null,
  scanPollTimer: null,
  ggosStatus: null,
  ggosTab: 'anticheat',
  ggosToolSearch: '',
  ggosAutologgers: [],
  pciMsiDevices: [],
  audioStatus: null,
  pendingRebootReasons: [],
  appSettings: null,
  telemetryTimerId: null,
  initialViewApplied: false,
  fpsHudStatus: null,
  supportStatus: null,
  supportFilter: 'all'
};

// Apply cached theme immediately before API responds (zero flash)
(function applyEarlyTheme() {
  try {
    const saved = localStorage.getItem('gg_theme');
    if (saved) document.documentElement.setAttribute('data-theme', saved);
  } catch { }
})();

const VIEW_META = {
  dashboard: ['Visão Geral', 'Diagnóstico inteligente do seu hardware e performance em tempo real'],
  advisor: ['Consultor do Setup', 'Análise personalizada dos seus componentes e recomendações sob medida'],
  tweaks: ['Otimizações do Windows', 'Controle granular e transparente de energia, GPU, rede, privacidade e interface'],
  services: ['Serviços & Processos', 'Perfis Básico, Recomendado, Competitivo e controle individual para enxugar processos do Windows'],
  inputlag: ['Mouse, Teclado & Input Lag', 'Ajustes de latência de periféricos, Timer Resolution 0.5 ms e medidor ao vivo de Hz'],
  display: ['Monitor & Vídeo', 'Resolução máxima, taxa máxima (Hz), Digital Vibrance, Gamma/Cores, input lag de tela e testes'],
  audio: ['Áudio Competitivo (PUBG / FPS)', 'Equalizer APO + LoudMax64 Brickwall Limiter: passos nítidos, proteção contra tiros e troca instantânea'],
  drivers: ['Drivers & GPU (Driver-Only)', 'Compatibilidade total Driver-Only, Catálogo Microsoft WHQL e Gerenciador PCI MSI Mode'],
  gamemode: ['Jogos & Zero Input Lag', 'Detector de jogos instalados com sugestões de zero input lag, perfis por jogo e Modo Jogo'],
  network: ['Rede & DNS', 'Benchmark de latência DNS em tempo real e otimizações da pilha de rede'],
  cleaner: ['Limpeza & Debloat', 'Libere espaço no SSD, controle a inicialização e remova bloatware com segurança'],
  ggos: ['Central ggOS (Setup & Suporte)', 'Todos os ajustes de Anti-Cheat, Recursos, Kernel/Boot, Reparos e 16 Ferramentas integrados ao gg'],
  safety: ['Segurança & Backup', 'Pontos de restauração, backup automático do registro e auditoria completa'],
  settings: ['Configurações do gg', 'Temas visuais, inicialização com o Windows, animações, telemetria e preferências do painel'],
  support: ['Suporte & Log de Erros', 'Auto-diagnóstico do ambiente, captura automática de erros e geração de relatório técnico']
};

// === API HELPER ===
function getVeloxToken() {
  const m = document.querySelector('meta[name="velox-token"]');
  return m ? (m.getAttribute('content') || '') : '';
}

async function api(path, method = 'GET', body = null) {
  const opts = { method, headers: {} };
  const token = getVeloxToken();
  if (token) opts.headers['X-Velox-Token'] = token;
  if (body !== null) {
    opts.headers['Content-Type'] = 'application/json';
    opts.body = JSON.stringify(body);
  }
  const res = await fetch(path, opts);
  return await res.json();
}

function escapeHtml(str) {
  if (str === null || str === undefined) return '';
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function escapeJsAttr(str) {
  if (str === null || str === undefined) return '';
  return escapeHtml(
    String(str)
      .replace(/\\/g, '\\\\')
      .replace(/'/g, "\\'")
      .replace(/\r?\n/g, ' ')
  );
}

function showToast(msg, type = 'info') {
  if (type !== 'err' && state.appSettings && state.appSettings.ShowToasts === false) return;
  const wrap = document.getElementById('toastContainer');
  const el = document.createElement('div');
  el.className = 'toast ' + (type === 'ok' ? 'ok' : type === 'err' ? 'err' : '');
  el.textContent = msg;
  wrap.appendChild(el);
  setTimeout(() => {
    el.style.opacity = '0';
    el.style.transform = 'translateX(16px)';
    el.style.transition = '0.25s ease';
    setTimeout(() => el.remove(), 260);
  }, 4200);
}

function openModal(title, htmlContent, buttons = [], wide = false) {
  document.getElementById('modalTitle').textContent = title;
  document.getElementById('modalBody').innerHTML = htmlContent;
  const card = document.querySelector('.modal-card');
  if (card) card.classList.toggle('wide', !!wide);
  const foot = document.getElementById('modalFooter');
  foot.innerHTML = '';
  if (buttons.length === 0) {
    buttons = [{ label: 'Fechar', cls: 'btn-primary', onClick: closeModal }];
  }
  buttons.forEach(b => {
    const btn = document.createElement('button');
    btn.className = 'btn ' + (b.cls || 'btn-ghost');
    btn.textContent = b.label;
    btn.onclick = () => { if (b.onClick) b.onClick(); };
    foot.appendChild(btn);
  });
  document.getElementById('modalBackdrop').classList.add('open');
}

function closeModal() {
  document.getElementById('modalBackdrop').classList.remove('open');
  state.procModalOpen = false;
  state.pendingModalOpen = false;
  if (state.procTimer) {
    clearInterval(state.procTimer);
    state.procTimer = null;
  }
}

// === NAVIGATION ===
function switchView(viewId) {
  document.querySelectorAll('.nav-item').forEach(b => {
    b.classList.toggle('active', b.dataset.view === viewId);
  });
  document.querySelectorAll('.view').forEach(v => {
    const isTarget = v.id === 'view-' + viewId;
    if (isTarget) {
      v.classList.remove('active');
      void v.offsetWidth; // restart crisp entrance animation
      v.classList.add('active');
    } else {
      v.classList.remove('active');
    }
  });
  const meta = VIEW_META[viewId] || ['gg', ''];
  const headerLeft = document.querySelector('.topbar-left');
  if (headerLeft) {
    headerLeft.classList.remove('anim-swap');
    void headerLeft.offsetWidth;
    headerLeft.classList.add('anim-swap');
  }
  document.getElementById('pageTitle').textContent = meta[0];
  document.getElementById('pageSubtitle').textContent = meta[1];
  const scroller = document.querySelector('.content-scroll');
  if (scroller) scroller.scrollTop = 0;

  if (viewId === 'services') loadServicesStatus();
  if (viewId === 'inputlag') loadInputStatus();
  if (viewId === 'display') loadDisplayStatus();
  else stopUfoTest();
  if (viewId === 'audio') loadAudioStatus();
  if (viewId === 'drivers') { loadDriversStatus(); loadPciMsiDevices(); }
  if (viewId === 'gamemode' && !state.gamesLoaded) scanGames();
  if (viewId === 'network' && !state.dnsLoaded) runDnsBenchmark();
  if (viewId === 'cleaner') {
    if (state.junkItems.length === 0) scanJunk();
    if (state.startupItems.length === 0) loadStartup();
  }
  if (viewId === 'ggos') { loadGgosStatus(); loadGgosAutologgers(); }
  if (viewId === 'safety') loadSafetyStatus();
  if (viewId === 'settings') loadSettingsView();
  if (viewId === 'support') loadSupportView();
}

function switchGameTab(tab) {
  document.querySelectorAll('[data-gametab]').forEach(b => b.classList.toggle('active', b.dataset.gametab === tab));
  document.querySelectorAll('.gametab-panel').forEach(p => p.classList.toggle('active', p.id === 'gametab-' + tab));
  if (tab === 'fpshud') loadFpsHudStatus();
}

function switchSubtab(tab) {
  document.querySelectorAll('.subtab').forEach(b => b.classList.toggle('active', b.dataset.subtab === tab));
  document.querySelectorAll('.subtab-panel').forEach(p => p.classList.toggle('active', p.id === 'subtab-' + tab));
  if (tab === 'startup' && state.startupItems.length === 0) loadStartup();
  if (tab === 'debloat' && state.debloatItems.length === 0) loadDebloat();
}

// === INITIAL LOAD ===
async function loadOverview() {
  try {
    const data = await api('/api/overview');
    state.hardware = data.hardware;
    state.analysis = data.analysis;
    state.tweaks = data.tweaks || [];
    state.gameMode = data.gameMode;
    state.profilesData = data.profiles || null;
    state.isAdmin = !!data.isAdmin;
    if (data.settings) {
      state.appSettings = data.settings;
      applySettingsUi(data.settings, data.port);
    }

    renderAllCoreViews();
    if (data.telemetry) updateTelemetryUi(data.telemetry);
    loadInputStatus();
    loadAudioStatus();
    document.getElementById('loadingOverlay').classList.add('hidden');

    if (!state.initialViewApplied && state.appSettings && state.appSettings.DefaultStartView && state.appSettings.DefaultStartView !== 'dashboard') {
      state.initialViewApplied = true;
      switchView(state.appSettings.DefaultStartView);
    } else {
      state.initialViewApplied = true;
    }
  } catch (err) {
    showToast('Erro ao carregar diagnóstico do sistema: ' + err.message, 'err');
  }
}

function renderAllCoreViews() {
  renderAdminStatus();
  renderDashboard();
  renderAdvisor();
  renderTweaks();
  renderGameMode();
  renderNetworkSpecs();
}

function renderAdminStatus() {
  const pill = document.getElementById('btnAdminStatus');
  const lbl = document.getElementById('adminStatusLabel');
  if (state.isAdmin) {
    pill.className = 'admin-pill is-admin';
    lbl.textContent = 'Modo Administrador';
    pill.title = 'gg está com privilégios completos de Administrador';
  } else {
    pill.className = 'admin-pill needs-admin';
    lbl.textContent = 'Elevar para Admin';
    pill.title = 'Clique para reiniciar o gg como Administrador e liberar todas as otimizações';
  }
}

// === RENDER DASHBOARD ===
function renderDashboard() {
  const hw = state.hardware;
  const an = state.analysis;
  if (!hw || !an) return;

  // Sidebar setup summary
  const gpuShort = hw.PrimaryGpu ? hw.PrimaryGpu.Name.replace('NVIDIA GeForce ', '').replace('AMD Radeon ', '') : 'GPU';
  document.getElementById('sidebarSetupText').textContent = (hw.IsLaptop ? 'Notebook' : 'Desktop') + ' • ' + gpuShort;
  document.getElementById('badgePending').textContent = an.PendingRecommendations;

  // Score Ring
  const score = an.OverallScore || 0;
  document.getElementById('overallScoreVal').textContent = score;
  const circumference = 2 * Math.PI * 66;
  const offset = circumference - (score / 100) * circumference;
  document.getElementById('scoreRingFg').style.strokeDashoffset = offset.toFixed(1);

  document.getElementById('profileTierBadge').textContent = an.ProfileTier;
  document.getElementById('profileTitle').textContent = an.ProfileTitle;
  document.getElementById('profileSubtitle').textContent = an.ProfileSubtitle;
  document.getElementById('aiVerdict').textContent = an.AiVerdict;
  document.getElementById('pendingCountHero').textContent = an.PendingRecommendations;

  renderDashboardProfiles();

  // Pillars
  const pillarsEl = document.getElementById('pillarsGrid');
  pillarsEl.innerHTML = (an.Pillars || []).map(p => {
    const colorCls = p.Score >= 85 ? 'emerald' : p.Score >= 60 ? 'cyan' : 'amber';
    return `
      <div class="pillar-card">
        <div class="pillar-top">
          <span class="pillar-name">${escapeHtml(p.Label)}</span>
          <span class="pillar-score mono ${colorCls}-text">${p.Score}</span>
        </div>
        <div class="mini-bar"><div class="mini-bar-fill ${colorCls}" style="width:${p.Score}%"></div></div>
        <div class="pillar-status">${escapeHtml(p.Status)}</div>
      </div>
    `;
  }).join('');

  // Hardware DNA Grid
  const primaryDisk = hw.Disks && hw.Disks.length ? hw.Disks[0] : null;
  const sysVol = hw.Volumes && hw.Volumes.length ? hw.Volumes[0] : null;
  const hwCards = [
    {
      label: 'Processador (CPU)',
      badge: hw.Cpu.Vendor,
      title: hw.Cpu.Name,
      meta: `${hw.Cpu.Cores} Núcleos / ${hw.Cpu.Threads} Threads • Base ${(hw.Cpu.MaxClockMhz / 1000).toFixed(2)} GHz${hw.Cpu.IsRyzenX3D ? ' • 3D V-Cache' : ''}`
    },
    {
      label: 'Placa de Vídeo (GPU)',
      badge: hw.PrimaryGpu.VramGb ? hw.PrimaryGpu.VramGb + ' GB VRAM' : hw.PrimaryGpu.Vendor,
      title: hw.PrimaryGpu.Name,
      meta: `Driver ${hw.PrimaryGpu.DriverVersion || 'N/D'} (${hw.PrimaryGpu.DriverDate || 'N/D'}) • HAGS: ${hw.Os.HagsEnabled ? 'Ativo' : 'Desativado'}`
    },
    {
      label: 'Memória RAM',
      badge: hw.Ram.Generation + (hw.Ram.SpeedMhz ? ' ' + hw.Ram.SpeedMhz + ' MHz' : ''),
      title: `${hw.Ram.TotalGb} GB • ${hw.Ram.ChannelMode}`,
      meta: hw.Ram.PossiblyMissingXmp
        ? '<span class="amber-text">Atenção: frequência JEDEC — verifique XMP/DOCP na BIOS</span>'
        : `Fabricante: ${escapeHtml(hw.Ram.Manufacturer)} • Frequência saudável`
    },
    {
      label: 'Armazenamento',
      badge: primaryDisk ? (primaryDisk.BusType === 'NVMe' ? 'NVMe SSD' : primaryDisk.MediaType) : 'Disco',
      title: primaryDisk ? `${primaryDisk.Model} (${primaryDisk.SizeGb} GB)` : 'Disco Local',
      meta: sysVol ? `Volume ${sysVol.Letter} ${sysVol.FreeGb} GB livres de ${sysVol.TotalGb} GB (${sysVol.UsedPercent}% em uso) • TRIM: ${hw.Os.TrimEnabled ? 'OK' : 'Off'}` : ''
    },
    {
      label: 'Sistema & Display',
      badge: hw.FormFactor,
      title: `${hw.Os.Name} ${hw.Os.DisplayVersion}`,
      meta: `Build ${hw.Os.BuildNumber} • Monitor ${hw.PrimaryResolution || 'N/D'} @ ${hw.PrimaryRefreshRateHz} Hz (${hw.MonitorCount} tela${hw.MonitorCount > 1 ? 's' : ''})`
    },
    {
      label: 'Rede & Saúde Geral',
      badge: hw.Network ? hw.Network.Type : 'Rede',
      title: hw.Network ? hw.Network.Name : 'Sem Rede',
      meta: `Velocidade: ${hw.Network ? hw.Network.SpeedMbps : 0} Mbps • ${hw.StartupItemCount} apps no boot • ~${hw.EstimatedJunkMb} MB de cache`
    }
  ];

  document.getElementById('dashboardHwGrid').innerHTML = hwCards.map(c => `
    <div class="hw-card">
      <div class="hw-card-top">
        <span class="hw-label">${escapeHtml(c.label)}</span>
        <span class="badge badge-cyan">${escapeHtml(c.badge)}</span>
      </div>
      <div class="hw-title">${escapeHtml(c.title)}</div>
      <div class="hw-meta">${c.meta}</div>
    </div>
  `).join('');
}

// === RENDER ADVISOR ===
function renderAdvisor() {
  const hw = state.hardware;
  const an = state.analysis;
  if (!hw || !an) return;

  document.getElementById('advTierBadge').textContent = an.ProfileTier;
  document.getElementById('advTitle').textContent = an.ProfileTitle + ' — ' + an.ProfileSubtitle;
  document.getElementById('advVerdict').textContent = an.AiVerdict;
  document.getElementById('advAppliedCount').textContent = an.AppliedRecommendations;
  document.getElementById('advPendingCount').textContent = an.PendingRecommendations;

  document.getElementById('strengthsList').innerHTML = (an.Strengths || []).map(s => `<li>${escapeHtml(s)}</li>`).join('');
  document.getElementById('bottlenecksList').innerHTML = (an.Bottlenecks || []).map(b => `<li>${escapeHtml(b)}</li>`).join('');

  document.querySelectorAll('#advisorFilterChips .chip').forEach(c => {
    c.classList.toggle('active', c.dataset.advfilter === state.advisorFilter);
  });

  const allRecs = an.Recommendations || [];
  const filteredRecs = allRecs.filter(r => {
    if (state.advisorFilter === 'pending') return r.IsActionable && !r.IsApplied;
    if (state.advisorFilter === 'done') return r.IsApplied;
    if (state.advisorFilter === 'guides') return r.ActionType === 'guide';
    return true;
  });

  const recList = document.getElementById('recommendationsList');
  if (filteredRecs.length === 0) {
    recList.innerHTML = `<div class="card"><p class="emerald-text" style="font-weight:600">${
      state.advisorFilter === 'pending'
        ? 'Excelente! Nenhuma recomendação pendente nesta aba — tudo o que era recomendado já está otimizado.'
        : 'Nenhum item encontrado para este filtro.'
    }</p></div>`;
  } else {
    recList.innerHTML = filteredRecs.map(r => {
      const statusBadge = r.IsApplied
        ? '<span class="badge badge-emerald">OTIMIZADO</span>'
        : (r.ActionType === 'guide' ? '<span class="badge badge-violet">GUIA DO SETUP</span>' : '<span class="badge badge-amber">PENDENTE</span>');

      let btnHtml = '';
      if (r.ActionType === 'tweak') {
        btnHtml = r.IsApplied
          ? `<button class="btn btn-ghost btn-sm" onclick="toggleTweak('${escapeHtml(r.TweakId)}', false)">Reverter</button>`
          : `<button class="btn btn-primary btn-sm" onclick="toggleTweak('${escapeHtml(r.TweakId)}', true)">Aplicar Agora</button>`;
      } else if (r.ActionType === 'navigate_cleaner') {
        btnHtml = `<button class="btn btn-secondary btn-sm" onclick="switchView('cleaner'); switchSubtab('junk')">Abrir Limpeza</button>`;
      } else if (r.ActionType === 'navigate_startup') {
        btnHtml = `<button class="btn btn-secondary btn-sm" onclick="switchView('cleaner'); switchSubtab('startup')">Gerenciar Boot</button>`;
      } else {
        btnHtml = `<button class="btn btn-secondary btn-sm" onclick="showGuideModal('${escapeHtml(r.Id)}')">Ver Passo a Passo</button>`;
      }

      return `
        <div class="rec-item ${r.IsApplied ? 'is-done' : ''}">
          <div class="rec-main">
            <div class="rec-tags">
              ${statusBadge}
              <span class="badge badge-cyan">${escapeHtml(r.Impact)}</span>
              <span class="badge">${escapeHtml(r.Category)}</span>
            </div>
            <div class="rec-title">${escapeHtml(r.Title)}</div>
            <div class="rec-reason">${escapeHtml(r.ReasonForSetup)}</div>
          </div>
          <div class="rec-action">${btnHtml}</div>
        </div>
      `;
    }).join('');
  }

  if (state.pendingModalOpen) renderPendingCenterContent();

  // Detailed Specs
  const disksHtml = (hw.Disks || []).map(d => `${escapeHtml(d.Model)} (${d.SizeGb} GB • ${d.BusType}/${d.MediaType})`).join('<br/>') || 'N/D';
  const gpusHtml = (hw.Gpus || []).map(g => `${escapeHtml(g.Name)} (${g.VramGb} GB VRAM • Driver ${g.DriverVersion})`).join('<br/>') || 'N/D';
  document.getElementById('specsDetailGrid').innerHTML = `
    <div class="card">
      <div class="card-header"><h3>Placa-Mãe, BIOS &amp; Sistema</h3></div>
      <div class="hw-meta">
        <strong>Placa-Mãe:</strong> ${escapeHtml(hw.Motherboard)}<br/>
        <strong>BIOS:</strong> ${escapeHtml(hw.BiosVersion)}<br/>
        <strong>Sistema:</strong> ${escapeHtml(hw.Os.Name)} ${escapeHtml(hw.Os.DisplayVersion)} (Build ${hw.Os.BuildNumber} ${hw.Os.Architecture})<br/>
        <strong>Plano de Energia:</strong> ${escapeHtml(hw.Os.ActivePowerPlanName)}<br/>
        <strong>VBS / Integridade de Memória:</strong> ${hw.Os.VbsEnabled ? 'Ativada' : 'Desativada'}
      </div>
    </div>
    <div class="card">
      <div class="card-header"><h3>GPUs &amp; Unidades de Disco</h3></div>
      <div class="hw-meta">
        <strong>GPUs Detectadas:</strong><br/>${gpusHtml}<br/><br/>
        <strong>Discos Físicos:</strong><br/>${disksHtml}
      </div>
    </div>
  `;
}

function showGuideModal(recId) {
  const rec = (state.analysis.Recommendations || []).find(r => r.Id === recId);
  if (!rec) return;
  openModal(rec.Title, `
    <p style="margin-bottom:12px"><strong>Por que recomendamos para o seu setup:</strong><br/>${escapeHtml(rec.ReasonForSetup)}</p>
    <div style="background:rgba(0,229,255,0.07);border:1px solid rgba(0,229,255,0.22);border-radius:12px;padding:14px">
      <strong class="cyan-text">Como configurar passo a passo:</strong><br/>
      <p style="margin-top:6px">${escapeHtml(rec.ManualGuide)}</p>
    </div>
  `);
}

// === RENDER TWEAKS ===
function renderTweaks() {
  const cats = ['Recomendadas', 'Todas'];
  state.tweaks.forEach(t => { if (!cats.includes(t.Category)) cats.push(t.Category); });

  const chipBar = document.getElementById('tweakCategoryChips');
  chipBar.innerHTML = cats.map(c => `
    <button class="chip ${state.selectedCategory === c ? 'active' : ''}" onclick="setTweakCategory('${escapeHtml(c)}')">${escapeHtml(c)}</button>
  `).join('');

  const q = state.searchQuery.toLowerCase().trim();
  const filtered = state.tweaks.filter(t => {
    if (state.selectedCategory === 'Recomendadas' && !t.RecommendedForSetup) return false;
    if (state.selectedCategory !== 'Recomendadas' && state.selectedCategory !== 'Todas' && t.Category !== state.selectedCategory) return false;
    if (q) {
      const hay = (t.Name + ' ' + t.Description + ' ' + t.TechnicalDetails + ' ' + t.Category).toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  const grid = document.getElementById('tweaksGrid');
  if (filtered.length === 0) {
    grid.innerHTML = '<div class="card"><p class="muted-sm">Nenhuma otimização encontrada para esse filtro.</p></div>';
    return;
  }

  grid.innerHTML = filtered.map(t => `
    <div class="tweak-card ${t.IsApplied ? 'applied' : ''}">
      <div>
        <div class="tweak-top">
          <div>
            <div class="rec-tags">
              <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : 'badge-amber'}">${escapeHtml(t.Safety)}</span>
              <span class="badge badge-cyan">${escapeHtml(t.ImpactTag)}</span>
              ${t.RecommendedForSetup ? '<span class="badge badge-violet">IDEAL PRO SEU PC</span>' : ''}
              ${t.RequiresAdmin ? '<span class="badge">ADMIN</span>' : ''}
            </div>
            <div class="tweak-title">${escapeHtml(t.Name)}</div>
          </div>
          <label class="switch-wrap">
            <input type="checkbox" ${t.IsApplied ? 'checked' : ''} onchange="toggleTweak('${escapeHtml(t.Id)}', this.checked)" />
            <span class="slider"></span>
          </label>
        </div>
        <p class="tweak-desc">${escapeHtml(t.Description)}</p>
      </div>
      <div class="tweak-setup-note">${escapeHtml(t.SetupNote)}</div>
      <div class="tweak-tech mono">${escapeHtml(t.TechnicalDetails)}</div>
      <div class="tweak-foot">
        <span>Estado atual: <strong>${escapeHtml(t.CurrentValueText)}</strong></span>
        <span class="${t.IsApplied ? 'emerald-text' : ''}">${t.IsApplied ? '● Aplicado' : '○ Padrão'}</span>
      </div>
    </div>
  `).join('');
}

function setTweakCategory(cat) {
  state.selectedCategory = cat;
  renderTweaks();
}

async function toggleTweak(id, enable) {
  try {
    const res = await api('/api/tweak', 'POST', { id, enable });
    if (res.Data && res.Data.tweaks) {
      state.tweaks = res.Data.tweaks;
      state.analysis = res.Data.analysis;
      state.hardware = res.Data.hardware;
      renderAllCoreViews();
      if (state.pendingModalOpen) renderPendingCenterContent();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao aplicar otimização: ' + err.message, 'err');
    renderTweaks();
  }
}

async function runSmartBoost() {
  const btn = document.getElementById('btnSmartBoost');
  if (btn) btn.disabled = true;
  try {
    const res = await api('/api/boost/smart', 'POST', {});
    if (res.Data && res.Data.tweaks) {
      state.tweaks = res.Data.tweaks;
      state.analysis = res.Data.analysis;
      state.hardware = res.Data.hardware;
      renderAllCoreViews();
      if (state.pendingModalOpen) renderPendingCenterContent();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro no Boost Inteligente: ' + err.message, 'err');
  } finally {
    if (btn) btn.disabled = false;
  }
}

// === LIVE TELEMETRY & SPARKLINES ===
async function pollTelemetry() {
  try {
    const t = await api('/api/telemetry');
    updateTelemetryUi(t);
  } catch { }
}

function updateTelemetryUi(t) {
  state.cpuHistory.push(t.CpuPercent);
  if (state.cpuHistory.length > 28) state.cpuHistory.shift();
  state.ramHistory.push(t.RamPercent);
  if (state.ramHistory.length > 28) state.ramHistory.shift();

  document.getElementById('miniCpu').textContent = t.CpuPercent.toFixed(0) + '%';
  document.getElementById('miniCpuBar').style.width = t.CpuPercent + '%';
  document.getElementById('miniRam').textContent = t.RamPercent.toFixed(0) + '%';
  document.getElementById('miniRamBar').style.width = t.RamPercent + '%';

  // Live NVIDIA GPU Telemetry (NVAPI)
  const gpuWrap = document.getElementById('miniGpuWrap');
  if (gpuWrap) {
    if (t.GpuTelemetryAvailable) {
      gpuWrap.style.display = 'block';
      document.getElementById('miniGpu').textContent = `${t.GpuLoadPercent}% • ${t.GpuTempC}°C`;
      document.getElementById('miniGpuBar').style.width = t.GpuLoadPercent + '%';
    } else {
      gpuWrap.style.display = 'none';
    }
  }

  // Pending Reboot Indicator in Topbar
  state.pendingRebootReasons = t.PendingRebootReasons || [];
  const rebBtn = document.getElementById('btnPendingReboot');
  const rebCnt = document.getElementById('pendingRebootCount');
  if (rebBtn && rebCnt) {
    const cnt = t.PendingRebootCount || 0;
    rebCnt.textContent = cnt;
    rebBtn.style.display = cnt > 0 ? 'inline-flex' : 'none';
  }

  // Tray Autostart toggle sync
  const trayChk = document.getElementById('chkStartWithWindowsTray');
  if (trayChk && typeof t.StartWithWindowsTray === 'boolean') {
    trayChk.checked = t.StartWithWindowsTray;
  }

  // FPS HUD Topbar & Settings quick sync
  if (typeof t.FpsOverlayActive === 'boolean') {
    const fpsBtn = document.getElementById('btnFpsHudToggle');
    const fpsLbl = document.getElementById('btnFpsHudLabel');
    if (fpsBtn && fpsLbl) {
      fpsBtn.classList.toggle('btn-primary', t.FpsOverlayActive);
      fpsBtn.classList.toggle('btn-ghost', !t.FpsOverlayActive);
      fpsLbl.textContent = t.FpsOverlayActive
        ? (t.LiveFps > 0 ? `${t.LiveFps} FPS` : 'FPS ON')
        : 'FPS HUD';
    }
    const cfgFps = document.getElementById('cfgFpsHudQuick');
    if (cfgFps) cfgFps.checked = t.FpsOverlayActive;
    const liveVal = document.getElementById('fpsHudLiveVal');
    if (liveVal && document.getElementById('gametab-fpshud') && document.getElementById('gametab-fpshud').classList.contains('active')) {
      liveVal.textContent = t.FpsOverlayActive ? (t.LiveFps > 0 ? t.LiveFps : '...') : '--';
    }
  }

  // Support Error Count sidebar badge
  if (typeof t.SupportErrorCount === 'number') {
    const errBdg = document.getElementById('badgeSupportErrors');
    if (errBdg) {
      errBdg.textContent = t.SupportErrorCount;
      errBdg.style.display = t.SupportErrorCount > 0 ? 'inline-block' : 'none';
    }
  }

  // Update Available Topbar Pill
  if (typeof t.UpdateAvailable === 'boolean') {
    const updBtn = document.getElementById('btnApplyUpdateTop');
    if (updBtn) {
      updBtn.style.display = t.UpdateAvailable ? 'inline-flex' : 'none';
      if (t.UpdateSummary) updBtn.title = t.UpdateSummary;
    }
  }

  document.getElementById('telCpuVal').textContent = t.CpuPercent.toFixed(1) + '%';
  document.getElementById('telRamVal').textContent = `${t.RamUsedGb}/${t.RamTotalGb} GB`;
  document.getElementById('telProcs').textContent = t.ProcessCount;
  document.getElementById('telUptime').textContent = t.UptimeHours + ' h';
  document.getElementById('telPower').textContent = t.ActivePowerPlan || 'Equilibrado';

  document.getElementById('gameModeDot').classList.toggle('on', !!t.GameModeActive);

  drawSparkline('cpuSparkline', state.cpuHistory, '#E4E4E7', 'rgba(228,228,231,0.18)');
  drawSparkline('ramSparkline', state.ramHistory, '#A1A1AA', 'rgba(161,161,170,0.16)');
}

function drawSparkline(canvasId, data, strokeColor, fillColor) {
  const c = document.getElementById(canvasId);
  if (!c) return;
  const ctx = c.getContext('2d');
  const w = c.width;
  const h = c.height;
  ctx.clearRect(0, 0, w, h);

  // Subtle grid line
  ctx.strokeStyle = 'rgba(255,255,255,0.06)';
  ctx.lineWidth = 1;
  ctx.beginPath();
  ctx.moveTo(0, h / 2);
  ctx.lineTo(w, h / 2);
  ctx.stroke();

  const step = w / (data.length - 1);
  ctx.beginPath();
  data.forEach((v, idx) => {
    const x = idx * step;
    const y = h - (Math.min(100, Math.max(0, v)) / 100) * (h - 6) - 3;
    if (idx === 0) ctx.moveTo(x, y);
    else ctx.lineTo(x, y);
  });

  ctx.strokeStyle = strokeColor;
  ctx.lineWidth = 2;
  ctx.stroke();

  ctx.lineTo(w, h);
  ctx.lineTo(0, h);
  ctx.closePath();
  const grad = ctx.createLinearGradient(0, 0, 0, h);
  grad.addColorStop(0, fillColor);
  grad.addColorStop(1, 'rgba(0,0,0,0)');
  ctx.fillStyle = grad;
  ctx.fill();
}

// === INTERACTIVE PROCESS MONITOR (CPU & RAM USAGE) ===
async function openProcessMonitor(sortBy = 'ram') {
  state.procSortBy = sortBy;
  state.procSearch = '';
  state.procModalOpen = true;
  state.pendingModalOpen = false;

  const shellHtml = `
    <div class="proc-summary-strip">
      <div class="stat-mini"><span class="stat-k">CPU Total</span><strong class="mono cyan-text" id="procModalCpu">--%</strong></div>
      <div class="stat-mini"><span class="stat-k">Memória RAM</span><strong class="mono violet-text" id="procModalRam">-- / -- GB</strong></div>
      <div class="stat-mini"><span class="stat-k">Processos Ativos</span><strong class="mono emerald-text" id="procModalCount">--</strong></div>
    </div>
    <div class="proc-toolbar">
      <div class="chip-bar">
        <button class="chip ${sortBy === 'ram' ? 'active' : ''}" id="procSortRam" onclick="setProcSort('ram')">Maior Uso de RAM</button>
        <button class="chip ${sortBy === 'cpu' ? 'active' : ''}" id="procSortCpu" onclick="setProcSort('cpu')">Maior Uso de CPU</button>
      </div>
      <div style="display:flex;gap:8px;align-items:center">
        <div class="search-box" style="width:210px;padding:6px 10px">
          <input type="text" id="procSearchInp" placeholder="Filtrar processo..." oninput="onProcSearch(this.value)" />
        </div>
        <button class="btn btn-secondary btn-sm" onclick="refreshProcessMonitor()">Atualizar</button>
      </div>
    </div>
    <div class="proc-table-wrap">
      <table class="proc-table">
        <thead>
          <tr>
            <th>Processo / Aplicativo</th>
            <th>PID</th>
            <th>CPU</th>
            <th>RAM</th>
            <th style="text-align:right">Ação</th>
          </tr>
        </thead>
        <tbody id="procTableBody">
          <tr><td colspan="5" class="muted-sm" style="padding:18px;text-align:center">Medindo consumo real de CPU e RAM por processo...</td></tr>
        </tbody>
      </table>
    </div>
    <p class="muted-xs">Processos críticos do Windows ficam protegidos automaticamente. Atualiza ao vivo a cada 3 segundos.</p>
  `;

  openModal('Monitor de Consumo — O que está usando CPU e RAM', shellHtml, [
    {
      label: 'Limpar RAM em Espera', cls: 'btn-secondary', onClick: async () => {
        const res = await api('/api/memory/flush', 'POST', {});
        showToast(res.Message, res.Success ? 'ok' : 'err');
        refreshProcessMonitor();
      }
    },
    { label: 'Fechar', cls: 'btn-primary', onClick: closeModal }
  ], true);

  await refreshProcessMonitor();
  if (state.procTimer) clearInterval(state.procTimer);
  state.procTimer = setInterval(() => {
    if (state.procModalOpen) refreshProcessMonitor();
  }, 3000);
}

async function refreshProcessMonitor() {
  if (!state.procModalOpen) return;
  try {
    const data = await api('/api/processes/top');
    if (!state.procModalOpen) return;
    state.procList = data.processes || [];
    if (data.telemetry) {
      const cpuEl = document.getElementById('procModalCpu');
      const ramEl = document.getElementById('procModalRam');
      const cntEl = document.getElementById('procModalCount');
      if (cpuEl) cpuEl.textContent = data.telemetry.CpuPercent.toFixed(1) + '%';
      if (ramEl) ramEl.textContent = `${data.telemetry.RamUsedGb} / ${data.telemetry.RamTotalGb} GB (${data.telemetry.RamPercent}%)`;
      if (cntEl) cntEl.textContent = data.telemetry.ProcessCount;
      updateTelemetryUi(data.telemetry);
    }
    renderProcessTable();
  } catch { }
}

function setProcSort(by) {
  state.procSortBy = by;
  const bRam = document.getElementById('procSortRam');
  const bCpu = document.getElementById('procSortCpu');
  if (bRam) bRam.classList.toggle('active', by === 'ram');
  if (bCpu) bCpu.classList.toggle('active', by === 'cpu');
  renderProcessTable();
}

function onProcSearch(val) {
  state.procSearch = (val || '').toLowerCase().trim();
  renderProcessTable();
}

function renderProcessTable() {
  const tbody = document.getElementById('procTableBody');
  if (!tbody) return;
  let rows = state.procList.slice();
  if (state.procSearch) {
    rows = rows.filter(p => (p.Name + ' ' + p.Title + ' ' + p.Pid).toLowerCase().includes(state.procSearch));
  }
  rows.sort((a, b) => state.procSortBy === 'cpu'
    ? (b.CpuPercent - a.CpuPercent) || (b.RamMb - a.RamMb)
    : (b.RamMb - a.RamMb) || (b.CpuPercent - a.CpuPercent));

  if (rows.length === 0) {
    tbody.innerHTML = '<tr><td colspan="5" class="muted-sm" style="padding:16px;text-align:center">Nenhum processo encontrado para este filtro.</td></tr>';
    return;
  }

  tbody.innerHTML = rows.slice(0, 30).map(p => {
    const cpuCls = p.CpuPercent >= 15 ? 'rose-text' : p.CpuPercent >= 5 ? 'amber-text' : 'cyan-text';
    const ramText = p.RamMb >= 1024 ? (p.RamMb / 1024).toFixed(2) + ' GB' : p.RamMb.toFixed(0) + ' MB';
    const ramCls = p.RamMb >= 1024 ? 'rose-text' : p.RamMb >= 300 ? 'amber-text' : 'violet-text';
    const actHtml = p.IsSystemProtected
      ? '<span class="badge">Sistema</span>'
      : `<button class="btn btn-danger btn-sm" onclick="killUserProcess(${p.Pid}, '${escapeJsAttr(p.Name)}')">Finalizar</button>`;
    return `
      <tr>
        <td>
          <div class="proc-name">${escapeHtml(p.Name)}.exe</div>
          ${p.Title ? `<div class="proc-title">${escapeHtml(p.Title)}</div>` : ''}
        </td>
        <td class="mono muted-sm">${p.Pid}</td>
        <td class="mono ${cpuCls}" style="font-weight:700">${p.CpuPercent.toFixed(1)}%</td>
        <td class="mono ${ramCls}" style="font-weight:700">${ramText}</td>
        <td style="text-align:right">${actHtml}</td>
      </tr>
    `;
  }).join('');
}

async function killUserProcess(pid, name) {
  const res = await api('/api/processes/kill', 'POST', { pid });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (res.Success) refreshProcessMonitor();
}

// === INTERACTIVE PENDING CENTER (O QUE FALTA ATIVAR) ===
async function openPendingCenterModal() {
  if (!state.inputStatus) await loadInputStatus();
  state.pendingModalOpen = true;
  state.procModalOpen = false;

  openModal('Central de Pendências — O que falta ativar', '<div id="pendingCenterBody"></div>', [
    {
      label: 'Aplicar Todas Seguras', cls: 'btn-primary', onClick: async () => {
        await runSmartBoost();
        await loadInputStatus();
        renderPendingCenterContent();
      }
    },
    { label: 'Fechar', cls: 'btn-ghost', onClick: closeModal }
  ], true);

  renderPendingCenterContent();
}

function renderPendingCenterContent() {
  const host = document.getElementById('pendingCenterBody');
  if (!host) return;

  const setupRecs = (state.analysis && state.analysis.Recommendations ? state.analysis.Recommendations : [])
    .filter(r => r.IsActionable && !r.IsApplied);
  const optionalTweaks = (state.tweaks || []).filter(t => !t.RecommendedForSetup && !t.IsApplied);
  const inputPending = (state.inputStatus && state.inputStatus.Tweaks ? state.inputStatus.Tweaks : [])
    .filter(t => !t.IsApplied);

  if (setupRecs.length === 0 && inputPending.length === 0 && optionalTweaks.length === 0) {
    host.innerHTML = `
      <div style="text-align:center;padding:24px 12px">
        <span class="badge badge-emerald" style="font-size:12px;padding:6px 14px;margin-bottom:10px">100% OTIMIZADO</span>
        <h3 style="margin-bottom:6px">Tudo o que era recomendado já está ativo!</h3>
        <p class="muted-sm">Seu setup está com todas as otimizações de sistema, mouse, teclado e limpeza em dia.</p>
      </div>
    `;
    return;
  }

  let html = '';

  if (setupRecs.length > 0) {
    html += `<div class="pending-group-title">Pendências Recomendadas para o seu Setup (${setupRecs.length})</div>`;
    html += setupRecs.map(r => {
      let btn = '';
      if (r.ActionType === 'tweak') {
        btn = `<button class="btn btn-primary btn-sm" onclick="toggleTweak('${escapeHtml(r.TweakId)}', true)">Ativar Agora</button>`;
      } else if (r.ActionType === 'navigate_cleaner') {
        btn = `<button class="btn btn-secondary btn-sm" onclick="closeModal(); switchView('cleaner'); switchSubtab('junk')">Ir para Limpeza</button>`;
      } else if (r.ActionType === 'navigate_startup') {
        btn = `<button class="btn btn-secondary btn-sm" onclick="closeModal(); switchView('cleaner'); switchSubtab('startup')">Gerenciar Boot</button>`;
      }
      return `
        <div class="pending-row">
          <div>
            <div style="display:flex;gap:6px;margin-bottom:4px">
              <span class="badge badge-amber">PENDENTE</span>
              <span class="badge badge-cyan">${escapeHtml(r.Impact)}</span>
              <span class="badge">${escapeHtml(r.Category)}</span>
            </div>
            <strong>${escapeHtml(r.Title)}</strong>
            <div class="muted-sm">${escapeHtml(r.ReasonForSetup)}</div>
          </div>
          <div style="flex-shrink:0">${btn}</div>
        </div>
      `;
    }).join('');
  } else {
    html += `<div class="pending-row" style="border-color:rgba(16,185,129,0.28)"><span class="emerald-text">✓ Todas as otimizações recomendadas do Consultor do Setup estão ativas!</span></div>`;
  }

  if (inputPending.length > 0) {
    html += `<div class="pending-group-title">Mouse, Teclado &amp; Input Lag Não Ativos (${inputPending.length})</div>`;
    html += inputPending.map(t => `
      <div class="pending-row">
        <div>
          <div style="display:flex;gap:6px;margin-bottom:4px">
            <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : t.Safety === 'Moderado' ? 'badge-amber' : 'badge-rose'}">${escapeHtml(t.Safety)}</span>
            <span class="badge badge-cyan">${escapeHtml(t.ImpactTag)}</span>
          </div>
          <strong>${escapeHtml(t.Name)}</strong>
          <div class="muted-sm">${escapeHtml(t.SetupNote)}</div>
        </div>
        <button class="btn btn-secondary btn-sm" onclick="applyInputFromPending('${escapeHtml(t.Id)}')">Ativar</button>
      </div>
    `).join('');
  }

  if (optionalTweaks.length > 0) {
    html += `<div class="pending-group-title">Otimizações Opcionais (Não obrigatórias no seu setup — ${optionalTweaks.length})</div>`;
    html += optionalTweaks.map(t => `
      <div class="pending-row">
        <div>
          <strong>${escapeHtml(t.Name)}</strong>
          <div class="muted-sm">${escapeHtml(t.SetupNote)}</div>
        </div>
        <button class="btn btn-ghost btn-sm" onclick="toggleTweak('${escapeHtml(t.Id)}', true)">Ativar Mesmo Assim</button>
      </div>
    `).join('');
  }

  host.innerHTML = html;
}

async function applyInputFromPending(id) {
  await toggleInputTweak(id, true);
  if (state.pendingModalOpen) renderPendingCenterContent();
}

// === DASHBOARD OPTIMIZATION PROFILES ===
function renderDashboardProfiles() {
  const grid = document.getElementById('dashboardProfilesGrid');
  if (!grid || !state.profilesData) return;
  const activeId = state.profilesData.ActiveProfileId || '';
  const list = state.profilesData.Profiles || [];

  grid.innerHTML = list.map(p => {
    const isAct = p.Id === activeId;
    const accent = p.Accent || 'cyan';
    const badgeCls = accent === 'emerald' ? 'badge-emerald' : accent === 'violet' ? 'badge-violet' : accent === 'amber' ? 'badge-amber' : 'badge-cyan';
    return `
      <div class="dash-profile-card accent-${escapeHtml(accent)} ${isAct ? 'is-active' : ''}">
        <div>
          <div class="rec-tags">
            <span class="badge ${badgeCls}">${escapeHtml(p.Badge || 'PERFIL')}</span>
            ${isAct ? '<span class="badge badge-emerald">● ATIVO</span>' : ''}
          </div>
          <h3>${escapeHtml(p.Name)}</h3>
          <p>${escapeHtml(p.Description)}</p>
        </div>
        <div class="profile-card-foot">
          <button class="btn ${isAct ? 'btn-secondary' : 'btn-primary'} btn-sm" onclick="applyDashboardProfile('${escapeHtml(p.Id)}')">
            ${isAct ? 'Reaplicar Perfil' : 'Aplicar Perfil'}
          </button>
          ${!p.IsBuiltIn ? `<button class="btn btn-ghost btn-sm" onclick="deleteCustomProfile('${escapeHtml(p.Id)}')" title="Excluir perfil">Excluir</button>` : ''}
        </div>
      </div>
    `;
  }).join('');
}

async function applyDashboardProfile(id) {
  showToast('Aplicando perfil de otimização...');
  try {
    const res = await api('/api/profiles/apply', 'POST', { id });
    if (res.Data) {
      if (res.Data.tweaks) state.tweaks = res.Data.tweaks;
      if (res.Data.analysis) state.analysis = res.Data.analysis;
      if (res.Data.hardware) state.hardware = res.Data.hardware;
      if (res.Data.profiles) state.profilesData = res.Data.profiles;
      renderAllCoreViews();
      loadInputStatus();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao aplicar perfil: ' + err.message, 'err');
  }
}

async function deleteCustomProfile(id) {
  const res = await api('/api/profiles/delete', 'POST', { id });
  if (res.Data) {
    state.profilesData = res.Data;
    renderDashboardProfiles();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

function openCreateProfileModal() {
  openModal('Criar Perfil Personalizado na Visão Geral', `
    <div class="profile-form-grid">
      <div class="profile-field">
        <label>Nome do Perfil</label>
        <input type="text" id="profName" placeholder="Ex: Meu Perfil PUBG, Stream + Jogos, Modo Silencioso..." />
      </div>
      <div class="profile-field">
        <label>Descrição Curta (opcional)</label>
        <input type="text" id="profDesc" placeholder="Deixe vazio para gerar automaticamente com base nas opções abaixo" />
      </div>
      <div class="profile-form-row">
        <div class="profile-field">
          <label>Serviços do Windows</label>
          <select class="velox-select" id="profSvcTier" style="width:100%">
            <option value="none">Não alterar serviços</option>
            <option value="basico">Básico Seguro (Telemetria/Lixo)</option>
            <option value="recomendado" selected>Recomendado Desempenho</option>
            <option value="competitivo">Competitivo Extremo</option>
          </select>
        </div>
        <div class="profile-field">
          <label>Perfil de Cor do Monitor</label>
          <select class="velox-select" id="profColor" style="width:100%">
            <option value="none" selected>Manter cores atuais</option>
            <option value="padrao">Padrão Original</option>
            <option value="fps">FPS Competitivo (Gamma + Vibrance)</option>
            <option value="vivid">Cores Vivas / Cinema</option>
            <option value="night">Conforto Noturno (Anti-Luz Azul)</option>
          </select>
        </div>
      </div>
      <label class="toggle-inline"><input type="checkbox" id="profSetupTweaks" checked /><span class="switch"></span><span>Aplicar Boost Inteligente do Setup (Energia, GPU, MMCSS, Rede)</span></label>
      <label class="toggle-inline"><input type="checkbox" id="profInputLag" checked /><span class="switch"></span><span>Aplicar Pacote Mouse &amp; Teclado Zero Input Lag (Raw 1:1, USB OFF)</span></label>
      <label class="toggle-inline"><input type="checkbox" id="profBgApps" checked /><span class="switch"></span><span>Desativar Apps UWP em 2º plano, Edge Background &amp; Tarefas Telemetria</span></label>
      <label class="toggle-inline"><input type="checkbox" id="profSvchost" /><span class="switch"></span><span>Agrupar processos svchost.exe (menos processos após reiniciar)</span></label>
      <label class="toggle-inline"><input type="checkbox" id="profTimer" /><span class="switch"></span><span>Ativar Timer Resolution 0.5 ms ao aplicar perfil</span></label>
    </div>
  `, [
    { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Salvar Perfil na Visão Geral', cls: 'btn-primary', onClick: async () => {
        const name = (document.getElementById('profName').value || '').trim();
        if (!name) { showToast('Digite um nome para o perfil!', 'err'); return; }
        const payload = {
          name,
          description: (document.getElementById('profDesc').value || '').trim(),
          applySetupTweaks: document.getElementById('profSetupTweaks').checked,
          applyInputZeroLag: document.getElementById('profInputLag').checked,
          servicesTier: document.getElementById('profSvcTier').value,
          groupSvchost: document.getElementById('profSvchost').checked,
          disableBgApps: document.getElementById('profBgApps').checked,
          colorPreset: document.getElementById('profColor').value,
          enableTimer05ms: document.getElementById('profTimer').checked
        };
        const res = await api('/api/profiles/save', 'POST', payload);
        if (res.Success && res.Data) {
          state.profilesData = res.Data;
          renderDashboardProfiles();
          closeModal();
        }
        showToast(res.Message, res.Success ? 'ok' : 'err');
      }
    }
  ]);
}

// === SERVICES & PROCESSES MODULE ===
async function loadServicesStatus() {
  try {
    const data = await api('/api/services/status');
    state.servicesStatus = data;
    renderServicesView();
  } catch (err) {
    showToast('Erro ao carregar serviços do Windows: ' + err.message, 'err');
  }
}

function renderServicesView() {
  const data = state.servicesStatus;
  if (!data) return;

  document.getElementById('svcHealthBadge').textContent = data.ProcessHealthLabel || 'PROCESSOS';
  document.getElementById('svcHealthAdvice').textContent = data.ProcessHealthAdvice || '';
  document.getElementById('svcTotalProcs').textContent = data.TotalProcesses;
  document.getElementById('svcSvchostCount').textContent = data.SvchostProcesses + ' svchost.exe';
  document.getElementById('svcOptimizedCount').textContent = data.OptimizedServicesCount;
  document.getElementById('svcManagedTotal').textContent = 'de ' + data.TotalManagedServices + ' serviços';

  const chk = document.getElementById('chkSvchostGroup');
  if (chk) chk.checked = !!data.SvchostGrouped;
  const sBadge = document.getElementById('svchostStatusBadge');
  if (sBadge) {
    sBadge.textContent = data.SvchostNeedsReboot ? 'REINÍCIO PENDENTE' : (data.SvchostGrouped ? 'AGRUPADO' : 'SEPARADO (PADRÃO)');
    sBadge.className = 'badge ' + (data.SvchostNeedsReboot ? 'badge-amber' : (data.SvchostGrouped ? 'badge-emerald' : ''));
  }
  const rAlert = document.getElementById('svchostRebootAlert');
  if (rAlert) rAlert.style.display = data.SvchostNeedsReboot ? 'block' : 'none';

  const chkBg = document.getElementById('chkBgAppsOff');
  if (chkBg) chkBg.checked = !!data.BackgroundAppsDisabled;
  const bBg = document.getElementById('bgAppsBadge');
  if (bBg) {
    bBg.textContent = data.BackgroundAppsDisabled ? 'DESATIVADOS (OTIMIZADO)' : 'ATIVOS (PADRÃO)';
    bBg.className = 'badge ' + (data.BackgroundAppsDisabled ? 'badge-emerald' : '');
  }

  const chkEdge = document.getElementById('chkEdgeBgOff');
  if (chkEdge) chkEdge.checked = !!data.EdgeBackgroundDisabled;
  const bEdge = document.getElementById('edgeBgBadge');
  if (bEdge) {
    bEdge.textContent = data.EdgeBackgroundDisabled ? 'DESATIVADO (OTIMIZADO)' : 'ATIVO (PADRÃO)';
    bEdge.className = 'badge ' + (data.EdgeBackgroundDisabled ? 'badge-emerald' : '');
  }

  const chkTel = document.getElementById('chkTelTasksOff');
  if (chkTel) chkTel.checked = !!data.TelemetryTasksDisabled;
  const bTel = document.getElementById('telTasksBadge');
  if (bTel) {
    bTel.textContent = data.TelemetryTasksDisabled ? 'DESATIVADAS (OTIMIZADO)' : 'ATIVAS (PADRÃO)';
    bTel.className = 'badge ' + (data.TelemetryTasksDisabled ? 'badge-emerald' : '');
  }

  document.querySelectorAll('#svcFilterChips .chip').forEach(c => {
    c.classList.toggle('active', c.dataset.svcfilter === state.svcFilter);
  });

  const q = (state.svcSearch || '').toLowerCase().trim();
  const filtered = (data.Services || []).filter(s => {
    if (state.svcFilter === 'Basico' && s.Tier !== 'Basico') return false;
    if (state.svcFilter === 'Recomendado' && s.Tier !== 'Recomendado') return false;
    if (state.svcFilter === 'Competitivo' && s.Tier !== 'Competitivo') return false;
    if (state.svcFilter === 'running' && s.CurrentStatus !== 'Em Execução') return false;
    if (state.svcFilter === 'pending' && s.IsOptimized) return false;
    if (q) {
      const hay = (s.DisplayName + ' ' + s.Name + ' ' + s.Category + ' ' + s.Description).toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  const list = document.getElementById('servicesList');
  if (filtered.length === 0) {
    list.innerHTML = '<div class="card"><p class="muted-sm">Nenhum serviço encontrado para este filtro.</p></div>';
    return;
  }

  list.innerHTML = filtered.map(s => {
    const tierCls = s.Tier === 'Basico' ? 'badge-emerald' : s.Tier === 'Recomendado' ? 'badge-cyan' : 'badge-amber';
    const tierLabel = s.Tier === 'Basico' ? 'Básico' : s.Tier;
    const isRunning = s.CurrentStatus === 'Em Execução';
    const isOff = s.StartMode === 'Desativado';
    const isMan = s.StartMode === 'Manual';
    const isAuto = s.StartMode === 'Automático';
    const isSafeWarn = s.Tier !== 'Competitivo' && s.SafeForThisSetup;

    return `
      <div class="svc-row ${s.IsOptimized ? 'optimized' : ''}">
        <div class="svc-main">
          <div class="rec-tags">
            <span class="badge ${tierCls}">${escapeHtml(tierLabel)}</span>
            <span class="badge">${escapeHtml(s.Category)}</span>
            <span class="badge ${isRunning ? 'badge-amber' : 'badge-emerald'}">${isRunning ? '● Em Execução' : '○ Parado'}</span>
            ${s.IsOptimized ? '<span class="badge badge-emerald">OTIMIZADO</span>' : ''}
          </div>
          <div class="svc-name-line">
            <strong>${escapeHtml(s.DisplayName)}</strong>
            <span class="svc-short mono">(${escapeHtml(s.Name)})</span>
          </div>
          <p class="muted-sm">${escapeHtml(s.Description)}</p>
          <div class="svc-warn ${isSafeWarn ? 'safe' : ''}">${escapeHtml(s.WarningNote)}</div>
        </div>
        <div class="svc-controls">
          <button class="svc-mode-btn ${isOff ? 'active-off' : ''}" onclick="setServiceMode('${escapeHtml(s.Name)}', 'disabled')">Desativar</button>
          <button class="svc-mode-btn ${isMan ? 'active-manual' : ''}" onclick="setServiceMode('${escapeHtml(s.Name)}', 'manual')">Manual</button>
          <button class="svc-mode-btn ${isAuto ? 'active-auto' : ''}" onclick="setServiceMode('${escapeHtml(s.Name)}', 'auto')">Auto</button>
        </div>
      </div>
    `;
  }).join('');
}

async function setServiceMode(name, mode) {
  const res = await api('/api/services/set', 'POST', { name, mode });
  if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function applyServiceProfile(profile, groupSvchost = false) {
  showToast('Aplicando perfil de serviços...');
  const res = await api('/api/services/profile', 'POST', { profile, groupSvchost });
  if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

function confirmCompetitiveProfile() {
  openModal('Aplicar Perfil Competitivo Extremo?', `
    <p style="margin-bottom:12px">Este perfil foi feito para PCs focados em <strong>máximo FPS e mínimo de processos</strong>.</p>
    <div style="background:rgba(245,158,11,0.09);border:1px solid rgba(245,158,11,0.3);border-radius:12px;padding:12px;margin-bottom:12px">
      <strong class="amber-text">O que será desativado/reduzido além do Recomendado:</strong>
      <ul style="margin:8px 0 0 18px;font-size:12.5px;line-height:1.6">
        <li><strong>Windows Search (WSearch):</strong> busca indexada de pastas fica mais lenta, mas elimina uso de disco em jogos.</li>
        <li><strong>Spooler de Impressão:</strong> desativa impressoras (você pode religar com 1 clique se precisar imprimir).</li>
        <li><strong>Serviços Xbox Live &amp; Biometria:</strong> religue se usar Xbox Game Pass ou Windows Hello.</li>
        <li><strong>Bluetooth</strong> é mantido em <em>Manual</em> (não quebra fones/controles, só inicia quando necessário).</li>
      </ul>
    </div>
    <label class="toggle-inline">
      <input type="checkbox" id="modalChkGroupSvchost" checked />
      <span class="switch"></span>
      <span>Também agrupar processos <code>svchost.exe</code> (reduz contagem total após reiniciar)</span>
    </label>
  `, [
    { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Aplicar Competitivo Agora', cls: 'btn-primary', onClick: () => {
        const chk = document.getElementById('modalChkGroupSvchost');
        const grp = chk ? chk.checked : false;
        closeModal();
        applyServiceProfile('competitivo', grp);
      }
    }
  ]);
}

function confirmRestoreServices() {
  openModal('Restaurar Serviços ao Padrão Original?', 'Todos os serviços gerenciados pelo gg e a configuração de agrupamento <code>svchost.exe</code> voltarão exatamente ao estado original salvo no backup.', [
    { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Restaurar Padrão', cls: 'btn-danger', onClick: () => {
        closeModal();
        applyServiceProfile('padrao', false);
      }
    }
  ]);
}

// === DRIVERS & GPU (DRIVER-ONLY + ONLINE UPDATER) ===
async function loadDriversStatus(forceRefresh = false, gpuPnpId = '') {
  try {
    if (gpuPnpId) state.selectedGpuPnpId = gpuPnpId;
    const qs = [];
    if (forceRefresh) qs.push('refresh=1');
    if (state.selectedGpuPnpId) qs.push('gpuPnpId=' + encodeURIComponent(state.selectedGpuPnpId));
    const url = '/api/drivers/status' + (qs.length > 0 ? '?' + qs.join('&') : '');
    const data = await api(url);
    state.driversStatus = data;
    renderDriversView();
  } catch (err) {
    showToast('Erro ao carregar status dos drivers: ' + err.message, 'err');
  }
}

async function selectDetectedGpu(pnpId) {
  state.selectedGpuPnpId = pnpId || '';
  await loadDriversStatus(false, state.selectedGpuPnpId);
}

function renderDriversView() {
  const data = state.driversStatus;
  if (!data) return;
  const g = data.Gpu;
  const gpus = data.DetectedGpus || [];

  if (g) {
    document.getElementById('drvGpuVendorBadge').textContent = g.Vendor || 'GPU';

    const famBadge = document.getElementById('drvGpuFamilyBadge');
    if (famBadge) {
      if (g.ModelFamily) {
        famBadge.textContent = g.ModelFamily;
        famBadge.style.display = 'inline-flex';
      } else {
        famBadge.style.display = 'none';
      }
    }

    const vramBadge = document.getElementById('drvGpuVramBadge');
    if (vramBadge) {
      if (g.VramGb && g.VramGb > 0) {
        vramBadge.textContent = g.VramGb.toFixed(1).replace('.0', '') + ' GB VRAM';
        vramBadge.style.display = 'inline-flex';
      } else {
        vramBadge.style.display = 'none';
      }
    }

    const formBadge = document.getElementById('drvGpuFormBadge');
    if (formBadge) {
      if (g.FormFactor) {
        formBadge.textContent = g.FormFactor;
        formBadge.style.display = 'inline-flex';
      } else {
        formBadge.style.display = 'none';
      }
    }

    const modeBadge = document.getElementById('drvInstallModeBadge');
    modeBadge.textContent = g.InstallMode || 'Driver Detectado';
    modeBadge.className = 'badge ' + (g.IsBasicDriver ? 'badge-rose' : (g.IsDriverOnly ? 'badge-emerald' : 'badge-amber'));

    document.getElementById('drvGpuName').textContent = g.GpuName || 'Placa de Vídeo';

    const rawParts = [];
    if (g.MatchedModelName) rawParts.push('Modelo: ' + g.MatchedModelName);
    if (g.ShortHardwareId) rawParts.push(g.ShortHardwareId);
    if (g.RawDriverVersion) rawParts.push('Build ' + g.RawDriverVersion);
    rawParts.push('NVAPI: ' + (g.NvApiAvailable ? 'Ativo' : 'N/A'));
    document.getElementById('drvRawInfo').textContent = rawParts.join(' • ');

    // Multi-GPU selector pills
    const selRow = document.getElementById('drvGpuSelectorRow');
    if (selRow) {
      if (gpus.length > 1) {
        selRow.style.display = 'flex';
        selRow.innerHTML = gpus.map(opt => `
          <button class="chip ${opt.IsPrimary ? 'active' : ''}" onclick="selectDetectedGpu('${escapeJsAttr(opt.PnpDeviceId)}')">
            ${opt.IsDedicated ? '★ ' : ''}${escapeHtml(opt.Name)}${opt.VramGb > 0 ? ' (' + opt.VramGb.toFixed(0) + 'GB)' : ''}
          </button>
        `).join('');
      } else {
        selRow.style.display = 'none';
        selRow.innerHTML = '';
      }
    }

    document.getElementById('drvInstalledVer').textContent = g.FriendlyVersion || 'N/D';
    const instSub = document.getElementById('drvInstalledDateSub');
    if (instSub) {
      instSub.textContent = g.DriverDate && g.DriverDate !== 'N/D'
        ? `${g.DriverDate}${g.DriverAgeDays > 0 ? ' (' + g.DriverAgeDays + 'd)' : ''}`
        : 'Data N/D';
    }

    document.getElementById('drvShaderMb').textContent = (g.ShaderCacheMb || 0).toFixed(1) + ' MB';
    const srcSub = document.getElementById('drvSourceSub');
    if (srcSub) srcSub.textContent = g.LatestSource || (g.IsDedicated ? 'GPU Dedicada' : 'GPU Integrada');

    const latEl = document.getElementById('drvLatestVer');
    const latSub = document.getElementById('drvLatestMetaSub');
    if (g.OnlineChecked && g.LatestVersion) {
      latEl.textContent = g.LatestVersion;
      latEl.className = 'mono ' + (g.UpdateAvailable ? 'amber-text' : 'emerald-text');
      if (latSub) {
        const meta = [];
        if (g.LatestReleaseDate) meta.push(g.LatestReleaseDate);
        if (g.LatestFileSize) meta.push(g.LatestFileSize);
        latSub.textContent = meta.length > 0 ? meta.join(' • ') : (g.UpdateAvailable ? 'Atualização disponível' : 'Atualizado');
      }
    } else {
      latEl.textContent = 'Clique em Buscar';
      latEl.className = 'mono muted-sm';
      if (latSub) latSub.textContent = 'Servidor Oficial + WHQL';
    }

    if (g.OnlineStatusMessage) {
      document.getElementById('drvOnlineMsg').textContent = g.OnlineStatusMessage;
    }

    const relBox = document.getElementById('drvReleaseSummary');
    if (relBox) {
      if (g.OnlineChecked && g.LatestReleaseSummary) {
        relBox.style.display = 'block';
        relBox.innerHTML = `<strong>${escapeHtml(g.LatestDriverName || 'Notas da Versão')}:</strong> ${escapeHtml(g.LatestReleaseSummary)}`;
      } else {
        relBox.style.display = 'none';
      }
    }

    const dlBtn = document.getElementById('btnDownloadGpuDriver');
    const hasExeUrl = g.OnlineChecked && g.LatestDownloadUrl && g.LatestDownloadUrl.toLowerCase().endsWith('.exe');
    const hasCatId = g.OnlineChecked && !!g.LatestCatalogUpdateId;
    if (hasExeUrl) {
      dlBtn.style.display = 'inline-flex';
      dlBtn.textContent = g.UpdateAvailable
        ? `Baixar & Instalar v${g.LatestVersion}${g.LatestFileSize ? ' (' + g.LatestFileSize + ')' : ''}`
        : `Baixar Instalador Oficial v${g.LatestVersion}`;
    } else if (hasCatId) {
      dlBtn.style.display = 'inline-flex';
      dlBtn.textContent = g.UpdateAvailable
        ? `Baixar & Instalar WHQL v${g.LatestVersion}`
        : `Reinstalar WHQL v${g.LatestVersion}`;
    } else {
      dlBtn.style.display = 'none';
    }
  }

  // Live Download & Installation Progress Card (auto-resume polling if active!)
  renderDriverDownloadProgress(data.Download);
  if (data.Download && data.Download.Active && !state.dlPollTimer) {
    startDriverDownloadPolling(false);
  }

  // Live Scan Progress (auto-resume polling if active!)
  if (data.ScanProgress && data.ScanProgress.Active) {
    renderDriverScanProgress(data.ScanProgress);
    if (!state.scanPollTimer) startDriverScanPolling();
  }

  // Microsoft Update Catalog & Windows Update Drivers
  const catList = data.CatalogUpdates || [];
  const wuList = data.PendingWindowsUpdates || [];
  const totalPend = catList.length + wuList.length;
  document.getElementById('wuDriversCountBadge').textContent = totalPend + ' disponíveis';
  document.getElementById('wuDriversStatusText').textContent = data.WindowsUpdateStatus || '';

  const btnSdio = document.getElementById('btnOpenSdioFromDrivers');
  if (btnSdio) btnSdio.style.display = data.HasSdio ? 'inline-flex' : 'none';
  const btnNvc = document.getElementById('btnOpenNvCleanFromDrivers');
  if (btnNvc) btnNvc.style.display = data.HasNvCleanstall ? 'inline-flex' : 'none';

  const wuEl = document.getElementById('wuDriversList');
  const btnInstWu = document.getElementById('btnInstallWuDrivers');
  btnInstWu.style.display = wuList.length > 0 ? 'inline-flex' : 'none';

  let rowsHtml = '';
  const catToolbar = document.getElementById('catBatchToolbar');
  if (catToolbar) catToolbar.style.display = catList.length > 0 ? 'block' : 'none';
  const catTotEl = document.getElementById('catTotalCount');
  if (catTotEl) catTotEl.textContent = catList.length;

  if (catList.length > 0) {
    rowsHtml += catList.map((c, idx) => `
      <div class="wu-driver-row" style="gap:10px">
        <input type="checkbox" class="cat-drv-chk" data-idx="${idx}" checked onchange="updateCatalogSelectionCount()" style="width:16px;height:16px;accent-color:var(--cyan);cursor:pointer;flex-shrink:0" />
        <div style="min-width:0;flex:1">
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap;margin-bottom:2px">
            <span class="badge badge-emerald">WHQL CATÁLOGO</span>
            <strong style="font-size:13px">${escapeHtml(c.DeviceName)}</strong>
          </div>
          <div class="muted-xs">${escapeHtml(c.Title)} • v<strong>${escapeHtml(c.Version)}</strong> (${escapeHtml(c.Date || 'N/D')}) • ${escapeHtml(c.SizeText || '')}</div>
          <div class="muted-xs">Instalado: ${escapeHtml(c.InstalledVersion || 'N/D')}</div>
        </div>
        <button class="btn btn-ghost btn-sm" onclick="installCatalogDriver('${escapeJsAttr(c.UpdateId)}','${escapeJsAttr(c.Title)}','${escapeJsAttr(c.Version)}')">Instalar</button>
      </div>
    `).join('');
  }
  if (wuList.length > 0) {
    rowsHtml += wuList.map(u => `
      <div class="wu-driver-row">
        <div>
          <strong style="font-size:13px">${escapeHtml(u.Title)}</strong>
          <div class="muted-xs" style="margin-top:2px">${escapeHtml(u.Manufacturer || 'Fabricante')} • ${escapeHtml(u.DriverClass || 'Sistema')} • ${escapeHtml(u.VersionDate || '')}</div>
        </div>
        <span class="badge badge-amber">WU WHQL</span>
      </div>
    `).join('');
  }
  wuEl.innerHTML = rowsHtml;
  updateCatalogSelectionCount();

  // Driver-Only Tweaks
  const tGrid = document.getElementById('driverOnlyTweaksGrid');
  tGrid.innerHTML = (data.DriverOnlyTweaks || []).map(t => `
    <div class="tweak-card ${t.IsApplied ? 'applied' : ''}">
      <div>
        <div class="tweak-top">
          <div>
            <div class="rec-tags">
              <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : 'badge-amber'}">${escapeHtml(t.Safety)}</span>
              <span class="badge badge-cyan">${escapeHtml(t.ImpactTag)}</span>
              <span class="badge">${escapeHtml(t.Category)}</span>
            </div>
            <div class="tweak-title">${escapeHtml(t.Name)}</div>
          </div>
          <label class="switch-wrap">
            <input type="checkbox" ${t.IsApplied ? 'checked' : ''} onchange="toggleDriverTweak('${escapeHtml(t.Id)}', this.checked)" />
            <span class="slider"></span>
          </label>
        </div>
        <p class="tweak-desc">${escapeHtml(t.Description)}</p>
      </div>
      <div class="tweak-setup-note">${escapeHtml(t.SetupNote)}</div>
      <div class="tweak-tech mono">${escapeHtml(t.TechnicalDetails)}</div>
      <div class="tweak-foot">
        <span>Estado: <strong>${escapeHtml(t.CurrentValueText)}</strong></span>
        <span class="${t.IsApplied ? 'emerald-text' : ''}">${t.IsApplied ? '● Ativo' : '○ Padrão'}</span>
      </div>
    </div>
  `).join('');

  // System Drivers Inventory Table
  const sys = data.SystemDrivers || [];
  const cats = ['Todos'];
  sys.forEach(d => { if (!cats.includes(d.Category)) cats.push(d.Category); });
  document.getElementById('sysDriverFilterChips').innerHTML = cats.map(c => `
    <button class="chip ${state.sysDriverCat === c ? 'active' : ''}" onclick="setSysDriverCat('${escapeHtml(c)}')">${escapeHtml(c)}</button>
  `).join('');

  const q = (state.sysDriverSearch || '').trim().toLowerCase();
  const filtered = sys.filter(d => {
    const catOk = state.sysDriverCat === 'Todos' || d.Category === state.sysDriverCat;
    if (!catOk) return false;
    if (!q) return true;
    const hay = `${d.DeviceName || ''} ${d.Provider || ''} ${d.HardwareId || ''} ${d.Version || ''} ${d.Category || ''}`.toLowerCase();
    return hay.includes(q);
  });

  const tbody = document.getElementById('sysDriversTableBody');
  const masterChk = document.getElementById('chkAllSysDrivers');
  if (masterChk) masterChk.checked = false;

  if (filtered.length === 0) {
    tbody.innerHTML = `<tr><td colspan="8" style="text-align:center;padding:18px" class="muted-sm">Nenhum driver encontrado para o filtro atual.</td></tr>`;
    updateSysDriverSelectionCount();
    return;
  }

  tbody.innerHTML = filtered.map(d => {
    const origIdx = sys.indexOf(d);
    const stCls = d.Status === 'Recente' ? 'badge-emerald' : (d.Status === 'Verificar' ? 'badge-amber' : 'badge-rose');
    const canCatalog = !!d.HardwareId;
    let actBtn = '';
    if (d.Category === 'Vídeo / GPU') {
      actBtn = `
        <button class="btn btn-secondary btn-sm" onclick="checkDriversOnline(true)">Oficial GPU</button>
        ${d.HardwareId ? `<button class="btn btn-ghost btn-sm" style="margin-left:4px" onclick="openCatalogDriverModal(${origIdx})">WHQL</button>` : ''}
      `;
    } else if (d.HardwareId) {
      const btnCls = d.Status === 'Antigo' ? 'btn-primary' : (d.Status === 'Verificar' ? 'btn-secondary' : 'btn-ghost');
      actBtn = `<button class="btn ${btnCls} btn-sm" onclick="openCatalogDriverModal(${origIdx})">Buscar / Instalar</button>`;
    } else {
      actBtn = `<span class="muted-xs">—</span>`;
    }
    return `
      <tr>
        <td style="text-align:center">
          ${canCatalog && d.Category !== 'Vídeo / GPU' ? `<input type="checkbox" class="sys-drv-chk" data-idx="${origIdx}" data-status="${escapeHtml(d.Status)}" onchange="updateSysDriverSelectionCount()" style="width:15px;height:15px;accent-color:var(--cyan);cursor:pointer" />` : ''}
        </td>
        <td><span class="badge badge-cyan">${escapeHtml(d.Category)}</span></td>
        <td>
          <strong>${escapeHtml(d.DeviceName)}</strong>
          ${d.HardwareId ? `<div class="muted-xs mono">${escapeHtml(d.HardwareId)}</div>` : ''}
        </td>
        <td class="muted-sm">${escapeHtml(d.Provider)}</td>
        <td class="mono">${escapeHtml(d.Version)}</td>
        <td class="mono">${escapeHtml(d.Date)}</td>
        <td><span class="badge ${stCls}">${escapeHtml(d.Status)}</span></td>
        <td style="text-align:right;white-space:nowrap">${actBtn}</td>
      </tr>
    `;
  }).join('');
  updateSysDriverSelectionCount();
}

function setSysDriverSearch(val) {
  state.sysDriverSearch = val || '';
  renderDriversView();
}

function updateCatalogSelectionCount() {
  const chks = Array.from(document.querySelectorAll('.cat-drv-chk'));
  const sel = chks.filter(c => c.checked).length;
  const el = document.getElementById('catSelectedCount');
  if (el) el.textContent = sel;
  const btn = document.getElementById('btnInstallSelectedCatalog');
  if (btn) btn.disabled = sel === 0;
}

function toggleAllCatalogChecks(checked) {
  document.querySelectorAll('.cat-drv-chk').forEach(c => { c.checked = checked; });
  updateCatalogSelectionCount();
}

async function installAllCatalogDrivers() {
  const list = state.driversStatus && state.driversStatus.CatalogUpdates ? state.driversStatus.CatalogUpdates : [];
  if (list.length === 0) { showToast('Nenhuma atualização disponível na fila.', 'err'); return; }
  await runBatchCatalogInstall(list.map(c => ({ updateId: c.UpdateId, title: c.Title, version: c.Version })));
}

async function installSelectedCatalogDrivers() {
  const list = state.driversStatus && state.driversStatus.CatalogUpdates ? state.driversStatus.CatalogUpdates : [];
  const chosen = [];
  document.querySelectorAll('.cat-drv-chk:checked').forEach(chk => {
    const idx = parseInt(chk.dataset.idx, 10);
    if (list[idx]) chosen.push({ updateId: list[idx].UpdateId, title: list[idx].Title, version: list[idx].Version });
  });
  if (chosen.length === 0) { showToast('Marque ao menos um driver para atualizar.', 'err'); return; }
  await runBatchCatalogInstall(chosen);
}

async function runBatchCatalogInstall(items) {
  closeModal();
  const res = await api('/api/drivers/catalog-install-batch', 'POST', { items });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (res.Success) {
    startDriverDownloadPolling(true);
  }
}

function updateSysDriverSelectionCount() {
  const sel = document.querySelectorAll('.sys-drv-chk:checked').length;
  const el = document.getElementById('sysDrvSelCount');
  if (el) el.textContent = sel;
  const btn = document.getElementById('btnBatchSearchSysDrivers');
  if (btn) btn.disabled = sel === 0;
}

function toggleAllSysDriverChecks(checked) {
  document.querySelectorAll('.sys-drv-chk').forEach(c => { c.checked = checked; });
  updateSysDriverSelectionCount();
}

function selectOutdatedSysDrivers() {
  let count = 0;
  document.querySelectorAll('.sys-drv-chk').forEach(c => {
    const isOld = c.dataset.status === 'Antigo' || c.dataset.status === 'Verificar';
    c.checked = isOld;
    if (isOld) count++;
  });
  updateSysDriverSelectionCount();
  showToast(count > 0 ? `${count} driver(s) antigos/pendentes selecionados!` : 'Nenhum driver antigo visível neste filtro.');
}

async function openBatchCatalogSearchModal() {
  const sys = state.driversStatus && state.driversStatus.SystemDrivers ? state.driversStatus.SystemDrivers : [];
  const devices = [];
  document.querySelectorAll('.sys-drv-chk:checked').forEach(chk => {
    const d = sys[parseInt(chk.dataset.idx, 10)];
    if (d && d.HardwareId) {
      devices.push({
        hardwareId: d.HardwareId,
        fullHardwareId: d.FullHardwareId || '',
        deviceName: d.DeviceName,
        installedVersion: d.RawVersion || d.Version,
        installedDate: d.Date || '',
        provider: d.Provider
      });
    }
  });
  if (devices.length === 0) { showToast('Selecione ao menos um driver na tabela.', 'err'); return; }

  openModal(`Buscar Atualizações WHQL (${devices.length} selecionados)`, `
    <div style="text-align:center;padding:24px 10px">
      <div class="loader-ring" style="margin:0 auto 12px"></div>
      <p>Consultando o Catálogo Oficial Microsoft para ${devices.length} dispositivo(s) selecionado(s)...</p>
    </div>
  `, [{ label: 'Fechar', cls: 'btn-ghost', onClick: closeModal }], true);

  try {
    const res = await api('/api/drivers/catalog-search-batch', 'POST', { devices });
    const found = res.Data || [];
    state.batchModalDrivers = found;
    const body = document.getElementById('modalBody');
    const foot = document.getElementById('modalFooter');
    if (!body) return;

    if (found.length === 0) {
      body.innerHTML = `<p class="muted-sm">Nenhum pacote WHQL correspondente foi encontrado no Catálogo Microsoft para os dispositivos selecionados.</p>`;
      return;
    }

    body.innerHTML = `
      <p class="muted-sm" style="margin-bottom:12px">Desmarque algum item caso não queira instalá-lo agora e clique em <strong>Atualizar Selecionados</strong> ou <strong>Atualizar Tudo</strong>:</p>
      <div style="display:flex;flex-direction:column;gap:10px;max-height:50vh;overflow-y:auto">
        ${found.map((c, idx) => `
          <label class="pending-row" style="cursor:pointer;gap:10px">
            <input type="checkbox" class="modal-cat-chk" data-idx="${idx}" ${c.IsNewer ? 'checked' : ''} style="width:16px;height:16px;accent-color:var(--cyan);flex-shrink:0" />
            <div style="min-width:0;flex:1">
              <div style="display:flex;gap:6px;flex-wrap:wrap;margin-bottom:4px">
                ${c.IsNewer ? '<span class="badge badge-emerald">MAIS NOVO</span>' : '<span class="badge">MESMA / DISP.</span>'}
                <span class="badge badge-cyan mono">v${escapeHtml(c.Version)}</span>
                <span class="badge">${escapeHtml(c.Date)}</span>
                <span class="badge">${escapeHtml(c.SizeText)}</span>
              </div>
              <strong>${escapeHtml(c.DeviceName)}</strong> — <span class="muted-sm">${escapeHtml(c.Title)}</span>
              <div class="muted-xs">Instalado: ${escapeHtml(c.InstalledVersion || 'N/D')}</div>
            </div>
          </label>
        `).join('')}
      </div>
    `;

    if (foot) {
      foot.innerHTML = '';
      const addBtn = (label, cls, fn) => {
        const b = document.createElement('button');
        b.className = 'btn ' + cls;
        b.textContent = label;
        b.onclick = fn;
        foot.appendChild(b);
      };
      addBtn('Fechar', 'btn-ghost', closeModal);
      addBtn('Atualizar Selecionados', 'btn-secondary', () => {
        const chosen = [];
        document.querySelectorAll('.modal-cat-chk:checked').forEach(c => {
          const it = state.batchModalDrivers[parseInt(c.dataset.idx, 10)];
          if (it) chosen.push({ updateId: it.UpdateId, title: it.Title, version: it.Version });
        });
        if (chosen.length === 0) { showToast('Marque ao menos um driver.', 'err'); return; }
        runBatchCatalogInstall(chosen);
      });
      addBtn(`Atualizar Tudo (${found.length})`, 'btn-primary', () => {
        runBatchCatalogInstall(found.map(it => ({ updateId: it.UpdateId, title: it.Title, version: it.Version })));
      });
    }
  } catch (err) {
    showToast('Erro na busca em lote: ' + err.message, 'err');
  }
}

async function openCatalogDriverModal(sysIdx) {
  const sys = state.driversStatus && state.driversStatus.SystemDrivers ? state.driversStatus.SystemDrivers : [];
  const d = sys[sysIdx];
  if (!d) return;

  openModal('Catálogo Microsoft WHQL — ' + d.DeviceName, `
    <div style="text-align:center;padding:24px 10px">
      <div class="loader-ring" style="margin:0 auto 12px"></div>
      <p>Consultando drivers oficiais WHQL no Catálogo Microsoft para:</p>
      <div class="mono cyan-text" style="margin-top:6px">${escapeHtml(d.HardwareId)}</div>
      <div class="muted-xs" style="margin-top:6px">Versão instalada: ${escapeHtml(d.RawVersion || d.Version)} (${escapeHtml(d.Date)})</div>
    </div>
  `, [{ label: 'Fechar', cls: 'btn-ghost', onClick: closeModal }], true);

  try {
    const res = await api('/api/drivers/catalog-search', 'POST', {
      hardwareId: d.HardwareId,
      fullHardwareId: d.FullHardwareId || '',
      deviceName: d.DeviceName,
      installedVersion: d.RawVersion || d.Version,
      installedDate: d.Date || '',
      provider: d.Provider
    });
    const list = res.Data || [];
    const body = document.getElementById('modalBody');
    if (!body) return;

    if (list.length === 0) {
      const catWebUrl = 'https://www.catalog.update.microsoft.com/Search.aspx?q=' + encodeURIComponent(d.HardwareId);
      body.innerHTML = `
        <div style="padding:10px 4px">
          <p class="muted-sm" style="margin-bottom:12px">Nenhum pacote WHQL correspondente foi retornado no Catálogo Microsoft para <code>${escapeHtml(d.HardwareId)}</code>.</p>
          <p class="muted-sm" style="margin-bottom:14px">Para drivers proprietários (como Chipset AMD/Intel ou periféricos específicos), recomendamos usar o <strong>SDIO</strong> (Snappy Driver Installer Origin) ou consultar o portal do fabricante.</p>
          <div style="display:flex;gap:8px;flex-wrap:wrap">
            ${state.driversStatus && state.driversStatus.HasSdio ? `<button class="btn btn-primary btn-sm" onclick="closeModal(); launchGgosTool('opt_sdio', false)">Abrir SDIO Agora</button>` : ''}
            <button class="btn btn-secondary btn-sm" onclick="openExternalUrl('${escapeJsAttr(catWebUrl)}')">Abrir Catálogo no Navegador</button>
          </div>
        </div>
      `;
      return;
    }

    body.innerHTML = `
      <div class="muted-sm" style="margin-bottom:12px">
        Dispositivo: <strong>${escapeHtml(d.DeviceName)}</strong> (<code class="mono">${escapeHtml(d.HardwareId)}</code>) •
        Instalado: <strong class="mono">${escapeHtml(d.RawVersion || d.Version)}</strong> (${escapeHtml(d.Date)})
      </div>
      <div style="display:flex;flex-direction:column;gap:10px;max-height:52vh;overflow-y:auto">
        ${list.map(c => `
          <div class="pending-row">
            <div style="min-width:0;flex:1">
              <div style="display:flex;gap:6px;flex-wrap:wrap;margin-bottom:4px">
                ${c.IsNewer ? '<span class="badge badge-emerald">MAIS NOVO</span>' : '<span class="badge">DISPONÍVEL</span>'}
                <span class="badge badge-cyan mono">v${escapeHtml(c.Version)}</span>
                <span class="badge">${escapeHtml(c.Date)}</span>
                <span class="badge">${escapeHtml(c.SizeText)}</span>
              </div>
              <strong>${escapeHtml(c.Title)}</strong>
              <div class="muted-xs" style="margin-top:2px">${escapeHtml(c.TargetOs)}</div>
            </div>
            <button class="btn ${c.IsNewer ? 'btn-primary' : 'btn-secondary'} btn-sm" onclick="installCatalogDriver('${escapeJsAttr(c.UpdateId)}','${escapeJsAttr(c.Title)}','${escapeJsAttr(c.Version)}')">Baixar &amp; Instalar</button>
          </div>
        `).join('')}
      </div>
    `;
  } catch (err) {
    showToast('Erro ao consultar Catálogo Microsoft: ' + err.message, 'err');
  }
}

async function installCatalogDriver(updateId, title, version) {
  closeModal();
  const res = await api('/api/drivers/catalog-install', 'POST', { updateId, title, version });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (res.Success) {
    startDriverDownloadPolling(true);
  }
}

function startDriverDownloadPolling(scrollIntoView = false) {
  if (state.dlPollTimer) clearInterval(state.dlPollTimer);
  const pollOnce = async () => {
    try {
      const p = await api('/api/drivers/download-progress');
      renderDriverDownloadProgress(p);
      if (scrollIntoView) {
        scrollIntoView = false;
        const box = document.getElementById('drvDownloadBox');
        if (box) box.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
      }
      if (!p.Active) {
        clearInterval(state.dlPollTimer);
        state.dlPollTimer = null;
        const kind = p.Completed ? 'ok' : (p.Cancelled ? 'warn' : 'err');
        showToast(p.StatusText || (p.Completed ? 'Driver instalado com sucesso!' : 'Processo encerrado.'), kind);
        loadDriversStatus(true);
      }
    } catch { }
  };
  pollOnce();
  state.dlPollTimer = setInterval(pollOnce, 450);
}

async function cancelDriverDownload() {
  const res = await api('/api/drivers/cancel-download', 'POST', {});
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function clearDriverProgress() {
  const res = await api('/api/drivers/clear-progress', 'POST', {});
  if (res.Success) {
    const box = document.getElementById('drvDownloadBox');
    if (box) box.style.display = 'none';
  } else {
    showToast(res.Message, 'err');
  }
}

async function openDriverDownloadedFile(launch) {
  const res = await api('/api/drivers/open-file', 'POST', { launch: !!launch });
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

function setSysDriverCat(cat) {
  state.sysDriverCat = cat;
  renderDriversView();
}

function formatDriverEta(sec) {
  if (!sec || sec <= 0) return '';
  if (sec < 60) return '~' + sec + 's';
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return `~${m}m ${String(s).padStart(2, '0')}s`;
}

function renderDriverDownloadProgress(dl) {
  const box = document.getElementById('drvDownloadBox');
  if (!box || !dl) return;
  const visible = dl.Active || dl.Completed || dl.Failed || dl.Cancelled;
  if (!visible) {
    box.style.display = 'none';
    return;
  }

  box.style.display = 'block';
  box.className = 'card drv-progress-card' +
    (dl.Completed ? ' state-ok' : (dl.Failed ? ' state-err' : (dl.Cancelled ? ' state-warn' : '')));

  const stageBadge = document.getElementById('drvProgStageBadge');
  if (stageBadge) {
    stageBadge.textContent = dl.StageLabel || (dl.Active ? 'Em andamento' : (dl.Completed ? 'Concluído' : 'Encerrado'));
    stageBadge.className = 'badge ' + (dl.Completed ? 'badge-emerald' : (dl.Failed ? 'badge-rose' : (dl.Cancelled ? 'badge-amber' : 'badge-cyan')));
  }

  const counterEl = document.getElementById('drvProgItemCounter');
  if (counterEl) {
    if (dl.TotalItems > 1) {
      counterEl.style.display = 'inline-flex';
      counterEl.textContent = `${dl.CurrentItemIndex || 1}/${dl.TotalItems}`;
    } else {
      counterEl.style.display = 'none';
    }
  }

  const speedEl = document.getElementById('drvProgSpeedBadge');
  if (speedEl) {
    if (dl.Active && dl.Stage === 'downloading' && dl.SpeedMbPerSec > 0.05) {
      speedEl.style.display = 'inline-flex';
      speedEl.textContent = dl.SpeedMbPerSec.toFixed(1) + ' MB/s';
    } else {
      speedEl.style.display = 'none';
    }
  }

  const etaEl = document.getElementById('drvProgEtaBadge');
  if (etaEl) {
    if (dl.Active && dl.Stage === 'downloading' && dl.EtaSeconds > 0) {
      etaEl.style.display = 'inline-flex';
      etaEl.textContent = formatDriverEta(dl.EtaSeconds);
    } else {
      etaEl.style.display = 'none';
    }
  }

  const titleEl = document.getElementById('drvProgItemTitle');
  if (titleEl) titleEl.textContent = dl.CurrentItemName || 'Driver Oficial';

  // Action buttons
  const btnCancel = document.getElementById('btnDrvCancelDl');
  const btnClear = document.getElementById('btnDrvClearProg');
  const btnFolder = document.getElementById('btnDrvOpenFolder');
  const btnLaunch = document.getElementById('btnDrvLaunchFile');
  if (btnCancel) btnCancel.style.display = (dl.Active && dl.CanCancel) ? 'inline-flex' : 'none';
  if (btnClear) btnClear.style.display = !dl.Active ? 'inline-flex' : 'none';
  if (btnFolder) btnFolder.style.display = (!dl.Active && dl.FilePath) ? 'inline-flex' : 'none';
  if (btnLaunch) btnLaunch.style.display = (!dl.Active && dl.CanLaunchFile && dl.FilePath) ? 'inline-flex' : 'none';

  // Track 1: Download %
  const dlPct = Math.max(0, Math.min(100, dl.DownloadPercent || 0));
  const dlBar = document.getElementById('drvDownloadBar');
  const dlPctEl = document.getElementById('drvDownloadPct');
  const dlLblEl = document.getElementById('drvDlTrackLabel');
  const isChunkedDl = dl.Active && dl.Stage === 'downloading' && !dl.HasKnownTotalSize && dl.DownloadedMb > 0;

  if (dlPctEl) {
    dlPctEl.textContent = isChunkedDl ? (dl.DownloadedMb.toFixed(1) + ' MB') : (dlPct + '%');
  }
  if (dlLblEl) {
    if (dl.TotalMb > 0) {
      dlLblEl.textContent = `Download do pacote • ${dl.DownloadedMb.toFixed(1)} / ${dl.TotalMb.toFixed(1)} MB`;
    } else if (dl.DownloadedMb > 0) {
      dlLblEl.textContent = `Download do pacote • ${dl.DownloadedMb.toFixed(1)} MB recebidos`;
    } else {
      dlLblEl.textContent = 'Download do pacote';
    }
  }
  if (dlBar) {
    const dlColor = dl.Failed && dlPct < 100 ? 'rose' : (dlPct >= 100 ? 'emerald' : 'cyan');
    dlBar.className = 'mini-bar-fill ' + dlColor + (isChunkedDl ? ' indeterminate' : '');
    if (!isChunkedDl) dlBar.style.width = dlPct + '%';
  }

  // Track 2: Installation %
  const instPct = Math.max(0, Math.min(100, dl.InstallPercent || 0));
  const instBar = document.getElementById('drvInstallBar');
  const instPctEl = document.getElementById('drvInstallPct');
  const instLblEl = document.getElementById('drvInstTrackLabel');

  if (instPctEl) instPctEl.textContent = instPct + '%';
  if (instLblEl) {
    if (dl.Stage === 'downloading' || dl.Stage === 'preparing') instLblEl.textContent = 'Instalação • Aguardando fim do download...';
    else if (dl.Stage === 'extracting') instLblEl.textContent = 'Instalação • Extraindo pacote WHQL...';
    else if (dl.Stage === 'installing') instLblEl.textContent = dl.Mode === 'gpu_exe' ? 'Instalação • Instalador oficial em execução...' : 'Instalação • Aplicando driver no Windows...';
    else if (dl.Stage === 'verifying') instLblEl.textContent = 'Instalação • Verificando driver instalado...';
    else if (dl.Completed) instLblEl.textContent = 'Instalação • Concluída';
    else if (dl.Failed) instLblEl.textContent = 'Instalação • Erro';
    else if (dl.Cancelled) instLblEl.textContent = 'Instalação • Cancelada';
    else instLblEl.textContent = 'Instalação no Windows';
  }
  if (instBar) {
    const instColor = dl.Failed ? 'rose' : (dl.Cancelled ? 'amber' : (dl.Completed ? 'emerald' : 'cyan'));
    instBar.className = 'mini-bar-fill ' + instColor;
    instBar.style.width = instPct + '%';
  }

  document.getElementById('drvDownloadText').textContent = dl.StatusText || 'Processando...';

  const logsEl = document.getElementById('drvDownloadLogs');
  if (logsEl) {
    const logs = dl.StepLogs || [];
    if (logs.length > 0) {
      logsEl.style.display = 'block';
      logsEl.innerHTML = logs.map(l => `<div>${escapeHtml(l)}</div>`).join('');
      logsEl.scrollTop = logsEl.scrollHeight;
    } else {
      logsEl.style.display = 'none';
    }
  }
}

function renderDriverScanProgress(sp) {
  const box = document.getElementById('drvScanBox');
  if (!box) return;
  if (!sp || !sp.Active) {
    box.style.display = 'none';
    return;
  }
  box.style.display = 'block';
  const pct = Math.max(0, Math.min(100, sp.Percent || 0));
  const extra = sp.CurrentTarget ? ` — ${sp.CurrentTarget}` : '';
  document.getElementById('drvScanText').textContent = (sp.StageText || 'Buscando drivers...') + extra;
  document.getElementById('drvScanPct').textContent = pct + '%';
  document.getElementById('drvScanBar').style.width = pct + '%';
}

function startDriverScanPolling() {
  if (state.scanPollTimer) clearInterval(state.scanPollTimer);
  state.scanPollTimer = setInterval(async () => {
    try {
      const sp = await api('/api/drivers/scan-progress');
      renderDriverScanProgress(sp);
      if (!sp.Active) {
        clearInterval(state.scanPollTimer);
        state.scanPollTimer = null;
      }
    } catch { }
  }, 350);
}

async function checkDriversOnline(gpuOnly = false) {
  const btn = document.getElementById('btnCheckDriversOnline');
  if (btn) btn.disabled = true;
  renderDriverScanProgress({ Active: true, Percent: 5, StageText: 'Identificando modelo da placa de vídeo...' });
  startDriverScanPolling();
  showToast(gpuOnly ? 'Consultando servidor oficial para sua placa de vídeo...' : 'Identificando GPU e buscando atualizações oficiais WHQL...');
  try {
    const res = await api('/api/drivers/check-online', 'POST', {
      gpuPnpId: state.selectedGpuPnpId || '',
      gpuOnly: !!gpuOnly
    });
    if (res.Data) {
      state.driversStatus = res.Data;
      renderDriversView();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao consultar atualizações online: ' + err.message, 'err');
  } finally {
    if (state.scanPollTimer) { clearInterval(state.scanPollTimer); state.scanPollTimer = null; }
    renderDriverScanProgress({ Active: false });
    if (btn) btn.disabled = false;
  }
}

async function startGpuDriverDownload() {
  const g = state.driversStatus && state.driversStatus.Gpu ? state.driversStatus.Gpu : null;
  if (!g) return;

  // Direct official GPU .exe installer (NVIDIA)
  if (g.LatestDownloadUrl && g.LatestDownloadUrl.toLowerCase().endsWith('.exe')) {
    const res = await api('/api/drivers/download-gpu', 'POST', {
      url: g.LatestDownloadUrl,
      version: g.LatestVersion,
      autoLaunch: true
    });
    showToast(res.Message, res.Success ? 'ok' : 'err');
    if (res.Success) startDriverDownloadPolling(true);
    return;
  }

  // Direct Microsoft Catalog WHQL .cab installer (AMD / Intel / Basic Display / Fallback)
  if (g.LatestCatalogUpdateId) {
    await installCatalogDriver(g.LatestCatalogUpdateId, g.LatestDriverName || g.GpuName, g.LatestVersion || '');
  }
}

async function toggleDriverTweak(id, enable) {
  const res = await api('/api/drivers/tweak', 'POST', { id, enable });
  if (res.Data) { state.driversStatus = res.Data; renderDriversView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

// === MONITOR & VIDEO MODULE ===
async function loadDisplayStatus() {
  try {
    const data = await api('/api/display/status');
    state.displayStatus = data;
    renderDisplayView();
  } catch (err) {
    showToast('Erro ao carregar dados do monitor: ' + err.message, 'err');
  }
}

function renderDisplayView() {
  const data = state.displayStatus;
  if (!data) return;

  // 1. Monitors Grid
  const mGrid = document.getElementById('monitorsGrid');
  const mons = data.Monitors || [];
  if (mons.length === 0) {
    mGrid.innerHTML = '<div class="card"><p class="muted-sm">Nenhum monitor detectado.</p></div>';
  } else {
    mGrid.innerHTML = mons.map((m, idx) => {
      const atMax = m.IsAtMaxResolution && m.IsAtMaxHz;
      const resOpts = (m.Modes || []).map(opt => {
        const sel = (opt.Width === m.CurrentWidth && opt.Height === m.CurrentHeight) ? 'selected' : '';
        return `<option value="${opt.Width}x${opt.Height}" ${sel}>${opt.Width} x ${opt.Height}</option>`;
      }).join('');
      const curMode = (m.Modes || []).find(o => o.Width === m.CurrentWidth && o.Height === m.CurrentHeight) || (m.Modes && m.Modes[0]);
      const hzList = curMode ? curMode.RefreshRates : [m.CurrentHz];
      const exactHzMatch = hzList.includes(m.CurrentHz);
      let hzSelected = false;
      const hzOpts = hzList.map(hz => {
        let sel = '';
        if (!hzSelected && (exactHzMatch ? hz === m.CurrentHz : Math.abs(hz - m.CurrentHz) <= 1)) {
          sel = 'selected';
          hzSelected = true;
        }
        return `<option value="${hz}" ${sel}>${hz} Hz</option>`;
      }).join('');

      return `
        <div class="monitor-card ${atMax ? 'at-max' : 'below-max'}">
          <div class="card-header" style="margin-bottom:0">
            <div>
              <div class="rec-tags">
                ${m.IsPrimary ? '<span class="badge badge-cyan">PRINCIPAL</span>' : '<span class="badge">SECUNDÁRIO</span>'}
                ${atMax
                  ? '<span class="badge badge-emerald">MÁXIMO ATIVO</span>'
                  : '<span class="badge badge-amber">ABAIXO DO MÁXIMO</span>'}
              </div>
              <h3 style="margin-top:4px">${escapeHtml(m.FriendlyName)}</h3>
              <span class="card-sub">${escapeHtml(m.AdapterName)} (${escapeHtml(m.DeviceName)})</span>
            </div>
            <button class="btn ${atMax ? 'btn-secondary' : 'btn-primary'} btn-sm" onclick="applyMonitorMax(${idx})">
              ${atMax ? 'Máximo Já Ativo' : 'Aplicar Máximo (' + m.MaxWidth + 'x' + m.MaxHeight + ' @ ' + m.MaxHz + 'Hz)'}
            </button>
          </div>
          <div class="monitor-stats">
            <div class="stat-mini">
              <span class="stat-k">Modo Atual</span>
              <strong class="mono cyan-text">${m.CurrentWidth}x${m.CurrentHeight} @ ${m.CurrentHz} Hz</strong>
            </div>
            <div class="stat-mini">
              <span class="stat-k">Máximo Suportado</span>
              <strong class="mono emerald-text">${m.MaxWidth}x${m.MaxHeight} @ ${m.MaxHz} Hz</strong>
            </div>
          </div>
          <div class="monitor-mode-bar">
            <select class="velox-select" id="selRes_${idx}" onchange="onMonitorResChange(${idx})">${resOpts}</select>
            <select class="velox-select" id="selHz_${idx}">${hzOpts}</select>
            <button class="btn btn-ghost btn-sm" onclick="applySelectedMonitorMode(${idx})">Aplicar Modo</button>
          </div>
        </div>
      `;
    }).join('');
  }

  // 2. Color & Vibrance State
  const c = data.Color;
  if (c) {
    document.getElementById('colorPresetBadge').textContent = c.ActivePreset || 'Padrão';
    const vibWrap = document.getElementById('vibranceSliderWrap');
    const vibSub = document.getElementById('vibranceSupportSub');
    if (c.VibranceSupported) {
      vibWrap.classList.remove('disabled');
      vibSub.textContent = 'NVIDIA NVAPI detectado: Digital Vibrance real + Gamma/Contraste LUT disponíveis';
    } else {
      vibWrap.classList.add('disabled');
      vibSub.textContent = 'Digital Vibrance nativo é exclusivo NVIDIA; Gamma, Brilho, Contraste e Temperatura funcionam em qualquer GPU';
    }
    document.getElementById('rngVibrance').value = c.VibrancePercent || 50;
    document.getElementById('valVibrance').textContent = (c.VibrancePercent || 50) + '%';
    document.getElementById('rngGamma').value = Math.round((c.Gamma || 1.0) * 100);
    document.getElementById('valGamma').textContent = (c.Gamma || 1.0).toFixed(2);
    document.getElementById('rngContrast').value = c.Contrast || 100;
    document.getElementById('valContrast').textContent = (c.Contrast || 100) + '%';
    document.getElementById('rngBrightness').value = c.Brightness || 0;
    document.getElementById('valBrightness').textContent = (c.Brightness || 0) + '%';
    document.getElementById('rngWarmth').value = c.Warmth || 0;
    document.getElementById('valWarmth').textContent = formatWarmthLabel(c.Warmth || 0);

    document.querySelectorAll('#colorPresetsGrid [data-colorpreset]').forEach(btn => {
      btn.classList.toggle('active', btn.dataset.colorpreset === (c.ActivePreset || 'Padrão'));
    });

    const chkLock = document.getElementById('chkColorLock');
    if (chkLock) chkLock.checked = !!c.ColorLockEnabled;
    const lockBadge = document.getElementById('colorLockStatusBadge');
    if (lockBadge) {
      lockBadge.textContent = c.ColorLockEnabled
        ? (c.ReapplyCount > 0 ? `Trava Ativa (${c.ReapplyCount}x protegida)` : 'Trava Ativa')
        : 'Desativada';
      lockBadge.className = 'badge ' + (c.ColorLockEnabled ? 'badge-emerald' : '');
    }
    const lutBadge = document.getElementById('colorLutBadge');
    if (lutBadge) {
      lutBadge.textContent = c.HardwareLutMatched ? 'LUT Confirmado no Hardware' : 'LUT Alterado Externamente';
      lutBadge.className = 'badge ' + (c.HardwareLutMatched ? 'badge-cyan' : 'badge-amber');
    }
    const lockSub = document.getElementById('colorLockSub');
    if (lockSub) {
      const parts = [];
      parts.push(c.CalibrationLoaderDisabled ? 'Calibration Loader OFF' : 'Calibration Loader ainda ativo');
      parts.push(c.GdiGammaRangeUnlocked ? 'GDI Range 256 OK' : 'GDI Range padrão');
      parts.push('Watchdog 3s + Alt+Tab/Wake/Hz');
      lockSub.textContent = parts.join(' • ');
    }
  }

  // 3. Display Input Lag Tweaks
  const grid = document.getElementById('displayTweaksGrid');
  grid.innerHTML = (data.Tweaks || []).map(t => `
    <div class="tweak-card ${t.IsApplied ? 'applied' : ''}">
      <div>
        <div class="tweak-top">
          <div>
            <div class="rec-tags">
              <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : 'badge-amber'}">${escapeHtml(t.Safety)}</span>
              <span class="badge badge-cyan">${escapeHtml(t.ImpactTag)}</span>
              <span class="badge">${escapeHtml(t.Category)}</span>
              ${t.RequiresAdmin ? '<span class="badge">ADMIN</span>' : ''}
            </div>
            <div class="tweak-title">${escapeHtml(t.Name)}</div>
          </div>
          <label class="switch-wrap">
            <input type="checkbox" ${t.IsApplied ? 'checked' : ''} onchange="toggleDisplayTweak('${escapeHtml(t.Id)}', this.checked)" />
            <span class="slider"></span>
          </label>
        </div>
        <p class="tweak-desc">${escapeHtml(t.Description)}</p>
      </div>
      <div class="tweak-setup-note">${escapeHtml(t.SetupNote)}</div>
      <div class="tweak-tech mono">${escapeHtml(t.TechnicalDetails)}</div>
      <div class="tweak-foot">
        <span>Estado: <strong>${escapeHtml(t.CurrentValueText)}</strong></span>
        <span class="${t.IsApplied ? 'emerald-text' : ''}">${t.IsApplied ? '● Ativo' : '○ Padrão'}</span>
      </div>
    </div>
  `).join('');
}

function onMonitorResChange(idx) {
  const m = state.displayStatus && state.displayStatus.Monitors ? state.displayStatus.Monitors[idx] : null;
  if (!m) return;
  const val = document.getElementById('selRes_' + idx).value;
  const parts = val.split('x');
  const w = parseInt(parts[0], 10);
  const h = parseInt(parts[1], 10);
  const opt = (m.Modes || []).find(o => o.Width === w && o.Height === h);
  const selHz = document.getElementById('selHz_' + idx);
  if (opt && selHz) {
    selHz.innerHTML = opt.RefreshRates.map(hz => `<option value="${hz}">${hz} Hz</option>`).join('');
  }
}

async function applyMonitorMax(idx) {
  const m = state.displayStatus && state.displayStatus.Monitors ? state.displayStatus.Monitors[idx] : null;
  const deviceName = m ? m.DeviceName : '';
  const res = await api('/api/display/apply-max', 'POST', { deviceName });
  if (res.Data) {
    state.displayStatus = res.Data;
    renderDisplayView();
    if (res.Success) refreshOverviewSilent();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function applySelectedMonitorMode(idx) {
  const m = state.displayStatus && state.displayStatus.Monitors ? state.displayStatus.Monitors[idx] : null;
  const deviceName = m ? m.DeviceName : '';
  const resVal = document.getElementById('selRes_' + idx).value.split('x');
  const hzVal = parseInt(document.getElementById('selHz_' + idx).value, 10);
  const res = await api('/api/display/set-mode', 'POST', {
    deviceName,
    width: parseInt(resVal[0], 10),
    height: parseInt(resVal[1], 10),
    hz: hzVal
  });
  if (res.Data) {
    state.displayStatus = res.Data;
    renderDisplayView();
    if (res.Success) refreshOverviewSilent();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function refreshOverviewSilent() {
  try {
    const data = await api('/api/overview');
    if (data && data.hardware) {
      state.hardware = data.hardware;
      state.analysis = data.analysis;
      state.tweaks = data.tweaks || state.tweaks;
      renderAllCoreViews();
    }
  } catch { }
}

function formatWarmthLabel(v) {
  if (v === 0) return 'Neutro (6500K)';
  return v > 0 ? `Quente (+${v} Filtro Azul)` : `Frio (${v})`;
}

async function quickVibrance(pct) {
  document.getElementById('rngVibrance').value = pct;
  document.getElementById('valVibrance').textContent = pct + '%';
  const res = await api('/api/display/vibrance', 'POST', { percent: pct });
  if (res.Data && state.displayStatus) { state.displayStatus.Color = res.Data; renderDisplayView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function toggleColorLock(enable) {
  const res = await api('/api/display/color-lock', 'POST', { enable });
  if (res.Data && state.displayStatus) {
    state.displayStatus.Color = res.Data;
    renderDisplayView();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function enableTrayForColors() {
  const res = await api('/api/system/tray-autostart', 'POST', { enable: true });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  pollTelemetry();
}

async function applyColorPreset(key) {
  const presets = {
    padrao: { gamma: 1.0, brightness: 0, contrast: 100, warmth: 0, vibrance: 50, preset: 'Padrão', reset: true },
    fps:    { gamma: 1.18, brightness: 2, contrast: 106, warmth: 0, vibrance: 82, preset: 'FPS Competitivo', reset: false },
    vivid:  { gamma: 1.02, brightness: 0, contrast: 108, warmth: 0, vibrance: 72, preset: 'Cores Vivas', reset: false },
    night:  { gamma: 0.98, brightness: -2, contrast: 98, warmth: 26, vibrance: 50, preset: 'Conforto Noturno', reset: false }
  };
  const cfg = presets[key] || presets.padrao;
  const res = await api('/api/display/color', 'POST', cfg);
  if (res.Data && state.displayStatus) {
    state.displayStatus.Color = res.Data;
    renderDisplayView();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function toggleDisplayTweak(id, enable) {
  const res = await api('/api/display/tweak', 'POST', { id, enable });
  if (res.Data) { state.displayStatus = res.Data; renderDisplayView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

// === LIVE UFO GHOSTING / HZ MOTION TEST & DEAD PIXEL TEST ===
function toggleUfoTest() {
  if (state.ufoRunning) stopUfoTest();
  else startUfoTest();
}

function startUfoTest() {
  const canvas = document.getElementById('ufoCanvas');
  if (!canvas) return;
  const ctx = canvas.getContext('2d');
  state.ufoRunning = true;
  document.getElementById('btnToggleUfo').textContent = 'Pausar Teste';

  let x1 = 0, x2 = 0, frameCount = 0;
  let lastSec = performance.now();
  let lastTime = performance.now();
  let toggleHalf = false;

  const loop = (now) => {
    if (!state.ufoRunning) return;
    const dt = Math.min(0.05, (now - lastTime) / 1000);
    lastTime = now;
    frameCount++;

    if (now - lastSec >= 500) {
      const hz = Math.round((frameCount * 1000) / (now - lastSec));
      const ms = hz > 0 ? (1000 / hz).toFixed(2) : '--';
      const elHz = document.getElementById('liveRafHz');
      const elInfo = document.getElementById('liveFrameTimeInfo');
      if (elHz) elHz.textContent = hz + ' Hz';
      if (elInfo) elInfo.textContent = `Taxa medida ao vivo: ${hz} Hz • Tempo por quadro: ${ms} ms`;
      frameCount = 0;
      lastSec = now;
    }

    const w = canvas.width;
    const h = canvas.height;
    ctx.fillStyle = '#121212';
    ctx.fillRect(0, 0, w, h);

    // Track divider
    ctx.strokeStyle = 'rgba(255,255,255,0.12)';
    ctx.beginPath();
    ctx.moveTo(0, h / 2);
    ctx.lineTo(w, h / 2);
    ctx.stroke();

    // Track 1: Full Refresh Rate
    x1 = (x1 + 420 * dt) % (w + 60);
    drawMotionBlock(ctx, x1 - 40, 14, '#F4F4F5', 'TAXA MÁXIMA');

    // Track 2: Half Refresh Rate (for visual comparison)
    toggleHalf = !toggleHalf;
    if (toggleHalf) x2 = (x2 + 420 * dt * 2) % (w + 60);
    drawMotionBlock(ctx, x2 - 40, h / 2 + 14, '#71717A', 'METADE (1/2)');

    state.ufoRafId = requestAnimationFrame(loop);
  };
  state.ufoRafId = requestAnimationFrame(loop);
}

function drawMotionBlock(ctx, x, y, color, label) {
  ctx.fillStyle = 'rgba(255,255,255,0.35)';
  ctx.font = '10px Consolas, monospace';
  ctx.fillText(label, 10, y + 22);

  // High-contrast vertical bars for ghosting inspection
  ctx.fillStyle = color;
  ctx.fillRect(x, y, 26, 34);
  ctx.fillStyle = '#FFFFFF';
  ctx.fillRect(x + 8, y + 6, 10, 22);
  ctx.fillStyle = '#070B14';
  ctx.fillRect(x + 11, y + 11, 4, 12);
}

function stopUfoTest() {
  state.ufoRunning = false;
  if (state.ufoRafId) {
    cancelAnimationFrame(state.ufoRafId);
    state.ufoRafId = null;
  }
  const btn = document.getElementById('btnToggleUfo');
  if (btn) btn.textContent = 'Iniciar Teste';
}

const PIXEL_COLORS = ['#000000', '#FFFFFF', '#FF0000', '#00FF00', '#0000FF', '#808080'];
let pixelColorIdx = 0;

function openDeadPixelTest() {
  const ov = document.getElementById('pixelOverlay');
  pixelColorIdx = 0;
  ov.style.background = PIXEL_COLORS[0];
  ov.classList.add('open');
  if (ov.requestFullscreen) ov.requestFullscreen().catch(() => {});
}

function closeDeadPixelTest() {
  const ov = document.getElementById('pixelOverlay');
  ov.classList.remove('open');
  if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(() => {});
}

// === MOUSE, KEYBOARD & INPUT LAG ===
async function loadInputStatus() {
  try {
    const data = await api('/api/input/status');
    state.inputStatus = data;
    renderInputStatus();
  } catch { }
}

function renderInputStatus() {
  const data = state.inputStatus;
  if (!data) return;

  const pending = Math.max(0, (data.TotalCount || 0) - (data.AppliedCount || 0));
  const badge = document.getElementById('badgeInputLag');
  if (badge) badge.textContent = pending;

  const summary = document.getElementById('inputAppliedSummary');
  if (summary) summary.textContent = `${data.AppliedCount} / ${data.TotalCount} ativos`;

  renderTimerUi(data.Timer);

  const grid = document.getElementById('inputTweaksGrid');
  if (!grid) return;
  grid.innerHTML = (data.Tweaks || []).map(t => `
    <div class="tweak-card ${t.IsApplied ? 'applied' : ''}">
      <div>
        <div class="tweak-top">
          <div>
            <div class="rec-tags">
              <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : t.Safety === 'Moderado' ? 'badge-amber' : 'badge-rose'}">${escapeHtml(t.Safety)}</span>
              <span class="badge badge-cyan">${escapeHtml(t.ImpactTag)}</span>
              <span class="badge">${escapeHtml(t.Category)}</span>
              ${t.RequiresAdmin ? '<span class="badge">ADMIN</span>' : ''}
            </div>
            <div class="tweak-title">${escapeHtml(t.Name)}</div>
          </div>
          <label class="switch-wrap">
            <input type="checkbox" ${t.IsApplied ? 'checked' : ''} onchange="toggleInputTweak('${escapeHtml(t.Id)}', this.checked)" />
            <span class="slider"></span>
          </label>
        </div>
        <p class="tweak-desc">${escapeHtml(t.Description)}</p>
      </div>
      <div class="tweak-setup-note">${escapeHtml(t.SetupNote)}</div>
      <div class="tweak-tech mono">${escapeHtml(t.TechnicalDetails)}</div>
      <div class="tweak-foot">
        <span>Estado: <strong>${escapeHtml(t.CurrentValueText)}</strong></span>
        <span class="${t.IsApplied ? 'emerald-text' : ''}">${t.IsApplied ? '● Otimizado' : '○ Padrão'}</span>
      </div>
    </div>
  `).join('');
}

function renderTimerUi(timer) {
  if (!timer) return;
  document.getElementById('timerCurMs').textContent = timer.CurrentMs.toFixed(2) + ' ms';
  document.getElementById('timerMaxMs').textContent = timer.MaxMs.toFixed(2) + ' ms';
  document.getElementById('timerMinMs').textContent = timer.MinMs.toFixed(2) + ' ms';
  const badge = document.getElementById('timerBadge');
  const btn = document.getElementById('btnToggleTimerRes');
  if (timer.BoostActive) {
    badge.textContent = '0.5 MS ATIVO';
    badge.className = 'badge badge-emerald';
    btn.textContent = 'Restaurar Timer Padrão';
    btn.className = 'btn btn-danger';
  } else {
    badge.textContent = 'PADRÃO';
    badge.className = 'badge';
    btn.textContent = 'Ativar Timer 0.5 ms (Baixa Latência)';
    btn.className = 'btn btn-secondary';
  }
}

async function toggleInputTweak(id, enable) {
  try {
    const res = await api('/api/input/tweak', 'POST', { id, enable });
    if (res.Data) {
      state.inputStatus = res.Data;
      renderInputStatus();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao aplicar ajuste: ' + err.message, 'err');
    loadInputStatus();
  }
}

// Live Mouse Polling Rate & Keyboard Repeat Testers
function initPeripheralTesters() {
  const pad = document.getElementById('mouseTestPad');
  let timestamps = [];
  let peakHz = 0;

  if (pad) {
    const onMove = (e) => {
      const evts = e.getCoalescedEvents ? e.getCoalescedEvents() : [e];
      const now = performance.now();
      for (let i = 0; i < evts.length; i++) timestamps.push(now);
      const cutoff = now - 500;
      while (timestamps.length && timestamps[0] < cutoff) timestamps.shift();
      if (timestamps.length >= 6) {
        const spanSec = Math.max(0.1, (timestamps[timestamps.length - 1] - timestamps[0]) / 1000);
        const hz = Math.round((timestamps.length - 1) / spanSec);
        if (hz > peakHz && hz <= 8500) peakHz = hz;
        const interval = hz > 0 ? (1000 / hz).toFixed(2) : '--';
        document.getElementById('mouseHzLive').textContent = hz + ' Hz';
        document.getElementById('mouseHzPeak').textContent = peakHz + ' Hz';
        document.getElementById('mouseIntervalMs').textContent = interval + ' ms';
        document.getElementById('mouseMsLive').textContent = 'Movimento contínuo detectado em tempo real';
        const verdict = peakHz >= 900 ? 'Competitivo (1000Hz+)' : peakHz >= 450 ? 'Bom (500Hz)' : 'Baixo (125Hz — verifique software do mouse)';
        document.getElementById('mouseHzVerdict').textContent = verdict;
      }
    };
    pad.addEventListener('pointermove', onMove);
    document.getElementById('btnResetMouseTest').addEventListener('click', () => {
      timestamps = [];
      peakHz = 0;
      document.getElementById('mouseHzLive').textContent = '0 Hz';
      document.getElementById('mouseHzPeak').textContent = '0 Hz';
      document.getElementById('mouseIntervalMs').textContent = '-- ms';
      document.getElementById('mouseHzVerdict').textContent = 'Aguardando';
    });
  }

  const kPad = document.getElementById('kbdTestPad');
  let downTime = 0;
  let firstRepeatMs = null;
  let repeatTimes = [];
  let totalKeys = 0;
  let activeKey = null;

  if (kPad) {
    kPad.addEventListener('keydown', (e) => {
      e.preventDefault();
      const now = performance.now();
      totalKeys++;
      document.getElementById('kbdLastKey').textContent = e.key === ' ' ? 'SPACE' : e.key.toUpperCase();
      document.getElementById('kbdTotalCount').textContent = totalKeys;
      if (!e.repeat) {
        activeKey = e.code;
        downTime = now;
        firstRepeatMs = null;
        repeatTimes = [];
      } else if (e.code === activeKey) {
        if (firstRepeatMs === null && downTime > 0) {
          firstRepeatMs = Math.round(now - downTime);
          document.getElementById('kbdDelayMs').textContent = firstRepeatMs + ' ms';
        }
        repeatTimes.push(now);
        if (repeatTimes.length >= 2) {
          const span = (repeatTimes[repeatTimes.length - 1] - repeatTimes[0]) / 1000;
          if (span > 0.05) {
            const cps = Math.round((repeatTimes.length - 1) / span);
            document.getElementById('kbdRateCps').textContent = cps + ' /s';
          }
        }
      }
    });
    kPad.addEventListener('keyup', () => { activeKey = null; });
    document.getElementById('btnResetKbdTest').addEventListener('click', () => {
      downTime = 0; firstRepeatMs = null; repeatTimes = []; totalKeys = 0; activeKey = null;
      document.getElementById('kbdLastKey').textContent = 'Clique & Segure';
      document.getElementById('kbdDelayMs').textContent = '-- ms';
      document.getElementById('kbdRateCps').textContent = '-- /s';
      document.getElementById('kbdTotalCount').textContent = '0';
    });
  }
}

// === GAMES DETECTOR & ZERO INPUT LAG PLAYBOOKS ===
async function scanGames() {
  const grid = document.getElementById('detectedGamesGrid');
  if (grid) grid.innerHTML = '<div class="card"><p class="muted-sm">Escaneando Steam, Epic Games, Riot Client e jogos em execução...</p></div>';
  try {
    const data = await api('/api/games/scan');
    state.gamesList = data.games || [];
    state.gamesLoaded = true;
    const instCount = data.installedCount || 0;
    document.getElementById('gamesInstalledCount').textContent = instCount;
    document.getElementById('gamesDetectorSummary').textContent =
      `Detectamos ${instCount} jogo${instCount === 1 ? '' : 's'} instalado${instCount === 1 ? '' : 's'} no PC! Todas as recomendações abaixo foram calibradas para ${data.gpuName} e monitor ${data.monitorHz} Hz.`;

    if (instCount === 0) state.gamesFilter = 'all';
    renderGamesGrid();
  } catch (err) {
    if (grid) grid.innerHTML = '<div class="card"><p class="rose-text">Erro ao escanear jogos: ' + escapeHtml(err.message) + '</p></div>';
  }
}

function renderGamesGrid() {
  document.querySelectorAll('#gamesFilterBar .chip').forEach(c => {
    c.classList.toggle('active', c.dataset.gfilter === state.gamesFilter);
  });

  const q = (state.gamesSearch || '').toLowerCase().trim();
  const filtered = state.gamesList.filter(g => {
    if (state.gamesFilter === 'installed' && !g.IsInstalled && !g.IsRunning) return false;
    if (q) {
      const hay = (g.Name + ' ' + g.Genre + ' ' + g.Launcher + ' ' + g.ExeName).toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  const grid = document.getElementById('detectedGamesGrid');
  if (!grid) return;
  if (filtered.length === 0) {
    grid.innerHTML = `<div class="card"><p class="muted-sm">Nenhum jogo encontrado neste filtro. Clique em <strong>Catálogo Completo</strong> para consultar guias Zero Input Lag de 11+ jogos populares.</p></div>`;
    return;
  }

  grid.innerHTML = filtered.map(g => `
    <div class="game-card ${g.IsRunning ? 'running' : g.IsInstalled ? 'installed' : ''}">
      <div>
        <div class="rec-tags">
          ${g.IsRunning ? '<span class="badge badge-cyan">● RODANDO AGORA</span>' : ''}
          ${g.IsInstalled ? `<span class="badge badge-emerald">INSTALADO • ${escapeHtml(g.Launcher)}</span>` : '<span class="badge">CATÁLOGO</span>'}
          <span class="badge">${escapeHtml(g.Genre)}</span>
          ${g.ProfileApplied ? '<span class="badge badge-violet">PERFIL ZERO LAG ATIVO</span>' : ''}
        </div>
        <div class="game-card-title">${escapeHtml(g.Name)}</div>
        <p class="muted-sm" style="margin-bottom:10px">${escapeHtml(g.ZeroInputLagSummary)}</p>
        <div class="game-fps-box">${escapeHtml(g.TargetFpsAdvice)}</div>
      </div>
      <div class="game-actions-row">
        <button class="btn btn-primary btn-sm" onclick="openGamePlaybook('${escapeHtml(g.Id)}')">Guia Zero Input Lag &amp; Configs</button>
        ${g.IsInstalled || g.ExeName ? (
          g.ProfileApplied
            ? `<button class="btn btn-ghost btn-sm" onclick="applyGameZeroLag('${escapeHtml(g.Id)}', false)">Reverter Perfil</button>`
            : `<button class="btn btn-secondary btn-sm" onclick="applyGameZeroLag('${escapeHtml(g.Id)}', true)">Aplicar Perfil 1-Clique</button>`
        ) : ''}
      </div>
    </div>
  `).join('');
}

function openGamePlaybook(gameId) {
  const g = state.gamesList.find(x => x.Id === gameId);
  if (!g) return;

  const tipsRows = (g.InGameSettings || []).map(t => `
    <tr>
      <td><strong>${escapeHtml(t.Setting)}</strong></td>
      <td><span class="badge badge-cyan">${escapeHtml(t.RecommendedValue)}</span></td>
      <td class="muted-sm">${escapeHtml(t.Reason)}</td>
    </tr>
  `).join('');

  const launchHtml = g.LaunchOptions ? `
    <div style="margin-top:14px">
      <strong>Opções de Inicialização Recomendadas (Steam / Launcher):</strong>
      <div class="launch-opt-box">
        <code class="mono cyan-text">${escapeHtml(g.LaunchOptions)}</code>
        <button class="btn btn-ghost btn-sm" onclick="copyText('${escapeJsAttr(g.LaunchOptions)}')">Copiar</button>
      </div>
    </div>
  ` : '';

  const exeInfo = g.ExePath
    ? `<div class="muted-xs mono" style="margin-top:10px">Executável detectado: ${escapeHtml(g.ExePath)}</div>`
    : (g.ExeName ? `<div class="muted-xs mono" style="margin-top:10px">Executável alvo: ${escapeHtml(g.ExeName)}</div>` : '');

  const flagsHtml = `
    <div style="margin-top:14px;padding:12px;background:rgba(16,185,129,0.07);border:1px solid rgba(16,185,129,0.22);border-radius:12px">
      <strong class="emerald-text">Perfil Zero Input Lag do Windows para este jogo:</strong>
      <div class="muted-sm" style="margin-top:6px">
        • GPU Alto Desempenho (DirectX UserGpuPreferences): <strong>${g.GpuPrefApplied ? 'Ativo' : 'Pendente'}</strong><br/>
        • Desativar Otimizações de Tela Cheia (DWM Bypass): <strong>${g.FsoDisabled ? 'Ativo' : 'Pendente'}</strong><br/>
        • Prioridade Alta de CPU (IFEO): <strong>${g.IfeoHighPriority ? 'Ativo' : 'Opcional'}</strong>
      </div>
      <label class="toggle-inline" style="margin-top:10px">
        <input type="checkbox" id="modalChkIfeo" ${g.IfeoHighPriority ? 'checked' : ''} />
        <span class="switch"></span>
        <span>Incluir Prioridade Alta de CPU automática (IFEO — Admin)</span>
      </label>
      ${exeInfo}
    </div>
  `;

  const buttons = [{ label: 'Fechar', cls: 'btn-ghost', onClick: closeModal }];
  if (g.ProfileApplied) {
    buttons.push({
      label: 'Reverter Perfil', cls: 'btn-danger', onClick: async () => {
        closeModal();
        await applyGameZeroLag(g.Id, false);
      }
    });
  }
  buttons.push({
    label: 'Aplicar Perfil Zero Input Lag', cls: 'btn-primary', onClick: async () => {
      const chk = document.getElementById('modalChkIfeo');
      const useIfeo = chk ? chk.checked : false;
      closeModal();
      await applyGameZeroLag(g.Id, true, useIfeo);
    }
  });

  openModal(`${g.Name} — Guia Zero Input Lag`, `
    <div class="game-fps-box" style="margin-bottom:12px">${escapeHtml(g.TargetFpsAdvice)}</div>
    <strong>Configurações Ideais Dentro do Jogo (Calibradas pro seu Setup):</strong>
    <table class="playbook-table">
      <thead><tr><th>Configuração</th><th>Ideal</th><th>Motivo</th></tr></thead>
      <tbody>${tipsRows}</tbody>
    </table>
    ${launchHtml}
    ${flagsHtml}
  `, buttons);
}

async function applyGameZeroLag(gameId, enable, includeIfeo = false) {
  const g = state.gamesList.find(x => x.Id === gameId);
  if (!g) return;
  try {
    const res = await api('/api/games/apply-profile', 'POST', {
      exePath: g.ExePath || '',
      exeName: g.ExeName || '',
      enable,
      includeIfeo
    });
    if (res.Data && Array.isArray(res.Data)) {
      state.gamesList = res.Data;
      renderGamesGrid();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao configurar jogo: ' + err.message, 'err');
  }
}

function copyText(text) {
  if (navigator.clipboard) {
    navigator.clipboard.writeText(text).then(() => showToast('Opções de inicialização copiadas!', 'ok'));
  }
}

// === GAME MODE ===
function renderGameMode() {
  const gm = state.gameMode;
  if (!gm) return;
  const active = !!gm.active;
  document.getElementById('gmOrb').classList.toggle('active', active);
  document.getElementById('gameModeDot').classList.toggle('on', active);

  const badge = document.getElementById('gmStatusBadge');
  badge.textContent = active ? 'ATIVO — ' + (gm.detectedGame || 'SESSÃO MANUAL') : 'EM ESPERA';
  badge.className = 'badge ' + (active ? 'badge-emerald' : '');

  const btn = document.getElementById('btnToggleGameMode');
  btn.textContent = active ? 'Encerrar Modo Jogo & Restaurar' : 'Ativar Modo Jogo Agora';
  btn.className = 'btn btn-lg ' + (active ? 'btn-danger' : 'btn-primary');

  document.getElementById('chkAutoDetectGame').checked = !!gm.autoDetect;

  const chkIslc = document.getElementById('chkAutoIslc');
  if (chkIslc) chkIslc.checked = !!gm.autoIslcEnabled;
  const selIslc = document.getElementById('selIslcThreshold');
  if (selIslc && gm.autoIslcThresholdMb) selIslc.value = String(gm.autoIslcThresholdMb);
  const stIslc = document.getElementById('islcStatsBadge');
  if (stIslc) stIslc.textContent = `${gm.autoIslcCleanCount || 0} limpezas • ${gm.autoIslcTotalFreedMb || 0} MB`;

  const list = document.getElementById('watchedGamesList');
  list.innerHTML = (gm.watchedGames || []).map(g => `<span class="game-tag mono">${escapeHtml(g)}.exe</span>`).join('');
}

// === NETWORK & DNS ===
function renderNetworkSpecs() {
  const net = state.hardware && state.hardware.Network ? state.hardware.Network : null;
  if (!net) return;
  document.getElementById('netTypeBadge').textContent = net.Type;
  document.getElementById('netSpecsGrid').innerHTML = `
    <div class="net-spec-box"><span>Adaptador</span><strong>${escapeHtml(net.Name)}</strong></div>
    <div class="net-spec-box"><span>Velocidade do Link</span><strong class="mono cyan-text">${net.SpeedMbps} Mbps</strong></div>
    <div class="net-spec-box"><span>Endereço IPv4</span><strong class="mono">${escapeHtml(net.IpAddress || 'N/D')}</strong></div>
    <div class="net-spec-box"><span>DNS Atual</span><strong class="mono">${escapeHtml((net.DnsServers || []).join(', ') || 'DHCP')}</strong></div>
  `;
}

async function runDnsBenchmark() {
  const grid = document.getElementById('dnsGrid');
  grid.innerHTML = '<div class="card"><p class="muted-sm">Medindo ping real para Cloudflare, Google, Quad9, OpenDNS e AdGuard...</p></div>';
  try {
    const data = await api('/api/network/dns-benchmark');
    state.dnsLoaded = true;
    if (data.adapter && state.hardware) {
      state.hardware.Network = data.adapter;
      renderNetworkSpecs();
    }
    grid.innerHTML = (data.providers || []).map(p => `
      <div class="dns-card ${p.IsFastest ? 'fastest' : ''}">
        <div>
          <div class="rec-tags">
            ${p.IsFastest ? '<span class="badge badge-emerald">MAIS RÁPIDO</span>' : ''}
            ${p.IsCurrent ? '<span class="badge badge-cyan">ATIVO AGORA</span>' : ''}
          </div>
          <div class="tweak-title">${escapeHtml(p.Name)}</div>
          <p class="muted-sm">${escapeHtml(p.Tagline)}</p>
        </div>
        <div style="display:flex;align-items:baseline;justify-content:space-between;margin:6px 0">
          <span class="dns-ping mono ${p.LatencyMs <= 25 ? 'emerald-text' : p.LatencyMs <= 60 ? 'cyan-text' : 'amber-text'}">
            ${p.Reachable ? p.LatencyMs + ' ms' : 'Offline'}
          </span>
          <span class="mono muted-sm">${escapeHtml(p.Primary)} / ${escapeHtml(p.Secondary)}</span>
        </div>
        <button class="btn ${p.IsFastest ? 'btn-primary' : 'btn-secondary'} btn-sm" onclick="applyDns('${escapeHtml(p.Primary)}','${escapeHtml(p.Secondary)}')">
          Aplicar este DNS
        </button>
      </div>
    `).join('');
  } catch (err) {
    grid.innerHTML = '<div class="card"><p class="rose-text">Erro no benchmark DNS: ' + escapeHtml(err.message) + '</p></div>';
  }
}

async function applyDns(primary, secondary) {
  const res = await api('/api/network/set-dns', 'POST', { primary, secondary, dhcp: false });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (res.Success) runDnsBenchmark();
}

async function runRepairTool(tool) {
  showToast('Executando ferramenta de reparo...');
  const res = await api('/api/safety/repair', 'POST', { tool });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  loadSafetyStatus();
}

// === CLEANER, STARTUP & DEBLOAT ===
async function scanJunk() {
  const list = document.getElementById('junkList');
  list.innerHTML = '<div class="card"><p class="muted-sm">Calculando arquivos temporários e caches...</p></div>';
  const items = await api('/api/cleaner/scan');
  state.junkItems = items || [];
  const total = state.junkItems.reduce((acc, i) => acc + (i.SizeMb || 0), 0);
  document.getElementById('cleanerTotalSize').textContent = total.toFixed(1) + ' MB';

  list.innerHTML = state.junkItems.map(i => `
    <div class="junk-row">
      <div class="junk-left">
        <input type="checkbox" class="junk-chk" value="${escapeHtml(i.Id)}" ${i.SafeByDefault ? 'checked' : ''} />
        <div>
          <div class="tweak-title" style="margin-bottom:2px">${escapeHtml(i.Name)}</div>
          <div class="muted-sm">${escapeHtml(i.Description)}</div>
          <div class="muted-xs mono">${escapeHtml(i.PathDisplay)}</div>
        </div>
      </div>
      <div>
        <div class="junk-size mono">${i.SizeMb.toFixed(1)} MB</div>
        <div class="muted-xs" style="text-align:right">${i.FileCount} arquivos</div>
      </div>
    </div>
  `).join('');
}

async function loadStartup() {
  const list = document.getElementById('startupList');
  list.innerHTML = '<p class="muted-sm">Lendo entradas de inicialização do Windows...</p>';
  const items = await api('/api/startup');
  state.startupItems = items || [];
  if (state.startupItems.length === 0) {
    list.innerHTML = '<p class="muted-sm">Nenhum item encontrado no Registro de inicialização.</p>';
    return;
  }
  list.innerHTML = state.startupItems.map(s => `
    <div class="startup-row">
      <div style="min-width:0;flex:1">
        <div style="display:flex;align-items:center;gap:8px;margin-bottom:4px">
          <strong>${escapeHtml(s.Name)}</strong>
          <span class="badge ${s.ImpactEstimate === 'Alto' ? 'badge-rose' : s.ImpactEstimate === 'Médio' ? 'badge-amber' : ''}">Impacto ${escapeHtml(s.ImpactEstimate)}</span>
          <span class="badge">${escapeHtml(s.Location)}</span>
        </div>
        <div class="muted-xs mono" style="word-break:break-all;margin:0">${escapeHtml(s.Command)}</div>
      </div>
      <label class="switch-wrap">
        <input type="checkbox" ${s.Enabled ? 'checked' : ''} onchange="toggleStartup('${escapeJsAttr(s.Id)}', this.checked)" />
        <span class="slider"></span>
      </label>
    </div>
  `).join('');
}

async function toggleStartup(id, enable) {
  const res = await api('/api/startup/toggle', 'POST', { id, enable });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  loadStartup();
}

async function loadDebloat() {
  const grid = document.getElementById('debloatGrid');
  grid.innerHTML = '<p class="muted-sm">Escaneando aplicativos UWP, pacotes Provisioned e rastros residuais no Windows...</p>';
  const items = await api('/api/debloat');
  state.debloatItems = items || [];
  const badge = document.getElementById('debloatFoundBadge');
  if (badge) badge.textContent = state.debloatItems.length + ' apps';

  if (state.debloatItems.length === 0) {
    grid.innerHTML = '<p class="emerald-text" style="font-weight:600">Excelente! Nenhum bloatware UWP ou pacote Provisioned da lista foi encontrado — seu Windows está completamente enxuto!</p>';
    updateExtremeSelectedCount();
    return;
  }
  grid.innerHTML = state.debloatItems.map(a => `
    <div class="debloat-card">
      <div class="debloat-left">
        <input type="checkbox" class="debloat-chk" value="${escapeHtml(a.PackageName)}" data-safe="${a.SafeToRemove ? '1' : '0'}" ${a.SafeToRemove ? 'checked' : ''} onchange="updateExtremeSelectedCount()" />
        <div style="min-width:0">
          <div class="rec-tags">
            <span class="badge">${escapeHtml(a.Category)}</span>
            ${a.SafeToRemove ? '<span class="badge badge-emerald">Seguro Remover</span>' : '<span class="badge badge-amber">Opcional</span>'}
            ${a.IsProvisioned ? '<span class="badge badge-violet">Provisioned</span>' : ''}
            ${a.ResidualMb > 0 ? `<span class="badge badge-cyan">${a.ResidualMb.toFixed(1)} MB rastros</span>` : ''}
          </div>
          <div class="tweak-title" style="margin-bottom:2px">${escapeHtml(a.DisplayName)}</div>
          <div class="muted-sm">${escapeHtml(a.Description)}</div>
          <div class="muted-xs mono" style="margin-top:2px">${escapeHtml(a.PackageName)}</div>
        </div>
      </div>
      <button class="btn btn-danger btn-sm" onclick="confirmRemoveApp('${escapeJsAttr(a.PackageName)}','${escapeJsAttr(a.DisplayName)}')">Remover Sem Rastros</button>
    </div>
  `).join('');
  updateExtremeSelectedCount();
}

function updateExtremeSelectedCount() {
  const chks = document.querySelectorAll('.debloat-chk:checked');
  const el = document.getElementById('extremeSelectedCount');
  if (el) el.textContent = chks.length;
}

function confirmExtremeDebloat() {
  const pkgs = Array.from(document.querySelectorAll('.debloat-chk:checked')).map(c => c.value);
  const removeOneDrive = document.getElementById('chkRemoveOneDrive').checked;
  const blockReinstall = document.getElementById('chkBlockAppReinstall').checked;

  if (pkgs.length === 0 && !removeOneDrive) {
    showToast('Selecione ao menos um aplicativo (ou OneDrive) para executar a Enxugada Extrema.', 'err');
    return;
  }

  openModal('Confirmar Enxugada Extrema (Sem Rastros)?', `
    <p style="margin-bottom:12px">O gg vai remover permanentemente <strong>${pkgs.length} aplicativo(s)</strong>${removeOneDrive ? ' + <strong>Microsoft OneDrive</strong>' : ''} em 4 camadas:</p>
    <ul class="insight-list bottlenecks" style="margin-bottom:12px">
      <li>Desinstalação para <strong>todos os usuários</strong> (<code>Remove-AppxPackage -AllUsers</code>)</li>
      <li>Remoção da imagem <strong>Provisioned</strong> (impede o Windows de recriar os apps)</li>
      <li>Exclusão das pastas residuais em <code>AppData\\Local\\Packages</code></li>
      ${blockReinstall ? '<li>Ativação do bloqueio contra reinstalação automática de bloatware</li>' : ''}
    </ul>
    <p class="emerald-text" style="font-size:12.5px">✓ Microsoft Store, Calculadora, Fotos, Windows Security e Anti-Cheats continuam 100% preservados.</p>
  `, [
    { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Executar Enxugada Extrema Agora', cls: 'btn-danger', onClick: async () => {
        closeModal();
        const res = await api('/api/debloat/extreme', 'POST', {
          packages: pkgs,
          removeOneDrive,
          blockReinstall
        });
        showToast(res.Message, res.Success ? 'ok' : 'err');
        if (res.Success) pollExtremeDebloatProgress();
      }
    }
  ]);
}

function pollExtremeDebloatProgress() {
  const box = document.getElementById('debloatProgressBox');
  if (box) box.style.display = 'block';
  const timer = setInterval(async () => {
    try {
      const p = await api('/api/debloat/progress');
      document.getElementById('debloatProgressText').textContent = p.StatusText || 'Processando...';
      document.getElementById('debloatProgressPct').textContent = (p.Percent || 0) + '%';
      document.getElementById('debloatProgressBar').style.width = (p.Percent || 0) + '%';
      if (!p.Active) {
        clearInterval(timer);
        showToast(p.StatusText || 'Enxugada Extrema concluída!', 'ok');
        loadDebloat();
      }
    } catch { clearInterval(timer); }
  }, 800);
}

function confirmRemoveApp(pkg, displayName) {
  openModal('Remover Aplicativo UWP', `Deseja desinstalar <strong>${escapeHtml(displayName)}</strong> (<code>${escapeHtml(pkg)}</code>) do usuário atual? Você pode reinstalá-lo pela Microsoft Store quando quiser.`, [
    { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Remover Agora', cls: 'btn-danger', onClick: async () => {
        closeModal();
        showToast('Removendo ' + displayName + '...');
        const res = await api('/api/debloat/remove', 'POST', { packageName: pkg });
        showToast(res.Message, res.Success ? 'ok' : 'err');
        if (res.Success) loadDebloat();
      }
    }
  ]);
}

// === CENTRAL GGOS (SETUP & SUPORTE INTEGRADOS) ===
function switchGgosTab(tab) {
  state.ggosTab = tab;
  document.querySelectorAll('[data-ggostab]').forEach(b => b.classList.toggle('active', b.dataset.ggostab === tab));
  document.querySelectorAll('.ggostab-panel').forEach(p => p.classList.toggle('active', p.id === 'ggostab-' + tab));
}

async function loadGgosStatus() {
  try {
    const data = await api('/api/ggos/status');
    state.ggosStatus = data;
    renderGgosView();
  } catch (err) {
    showToast('Erro ao carregar Central ggOS: ' + err.message, 'err');
  }
}

function renderGgosView() {
  const data = state.ggosStatus;
  if (!data) return;
  const ac = data.AntiCheat || {};
  const boot = data.Boot || {};

  // Header badges
  const detBadge = document.getElementById('ggosDetectBadge');
  if (detBadge) {
    detBadge.textContent = ac.IsGgosDetected ? 'GGOS DETECTADO' : 'WINDOWS 10 COMPATÍVEL';
    detBadge.className = 'badge ' + (ac.IsGgosDetected ? 'badge-emerald' : 'badge-cyan');
  }
  const devBadge = document.getElementById('ggosDevconBadge');
  if (devBadge) {
    devBadge.textContent = ac.DevconAvailable ? 'devcon OK' : 'devcon ausente';
    devBadge.className = 'badge ' + (ac.DevconAvailable ? 'badge-cyan' : 'badge-amber');
  }
  const sub = document.getElementById('ggosBannerSub');
  if (sub && ac.OemModel) {
    sub.textContent = `Sistema detectado: ${ac.OemModel} • Todos os ajustes de Setup & Suporte integrados com leitura real`;
  }

  // 1. Anti-Cheat live status strip
  const acGrid = document.getElementById('ggosAcStatusGrid');
  if (acGrid) {
    const mitLabel = ac.MitigationProfile === 'valorant_pubg' ? 'Valorant / PUBG'
      : ac.MitigationProfile === 'ggos_classic' ? 'ggOS Clássico'
      : ac.MitigationProfile === 'windows_default' ? 'Padrão Windows' : 'Personalizado';
    const depOk = (ac.DepNxMode || '').toLowerCase() !== 'alwaysoff';
    const hvciOk = !!(ac.VbsEnabled && ac.HvciEnabled);
    const tiles = [
      { k: 'Secure Boot', v: ac.SecureBootEnabled ? 'Ativado' : 'Desativado', ok: ac.SecureBootEnabled },
      { k: 'TPM 2.0', v: ac.TpmServiceReady ? 'Pronto' : 'Desativado', ok: ac.TpmServiceReady },
      { k: 'DEP / NX', v: ac.DepNxMode || 'OptIn', ok: depOk },
      { k: 'CFG (Kernel)', v: ac.CfgEnabled ? 'Ativado' : 'Desativado', ok: ac.CfgEnabled },
      { k: 'VBS + HVCI', v: ac.VbsRunning ? 'Rodando (OK)' : (hvciOk ? 'Ativado (Reinicie)' : 'Desativado'), ok: ac.VbsRunning || hvciOk },
      { k: 'Mitigações', v: mitLabel, ok: ac.MitigationProfile === 'valorant_pubg' || ac.MitigationProfile === 'windows_default' }
    ];
    acGrid.innerHTML = tiles.map(t => `
      <div class="ggos-ac-tile ${t.ok ? 'ok' : 'warn'}">
        <span class="ac-k">${escapeHtml(t.k)}</span>
        <span class="ac-v">${escapeHtml(t.v)}</span>
      </div>
    `).join('');
  }

  const hvciBadge = document.getElementById('ggosHvciBadge');
  if (hvciBadge) {
    hvciBadge.textContent = (ac.VbsEnabled && ac.HvciEnabled) ? (ac.VbsRunning ? 'ATIVO (EM EXECUÇÃO)' : 'ATIVADO') : 'DESATIVADO (MÁX FPS)';
    hvciBadge.className = 'badge ' + ((ac.VbsEnabled && ac.HvciEnabled) ? 'badge-emerald' : 'badge-amber');
  }
  const depBadge = document.getElementById('ggosDepBadge');
  if (depBadge) {
    depBadge.textContent = ac.DepNxMode || 'OptIn';
    depBadge.className = 'badge ' + ((ac.DepNxMode || '').toLowerCase() !== 'alwaysoff' ? 'badge-emerald' : 'badge-amber');
  }
  const mitBadge = document.getElementById('ggosMitBadge');
  if (mitBadge) {
    const ml = ac.MitigationProfile === 'valorant_pubg' ? 'VALORANT / PUBG'
      : ac.MitigationProfile === 'ggos_classic' ? 'GGOS CLÁSSICO'
      : ac.MitigationProfile === 'windows_default' ? 'PADRÃO WINDOWS' : 'CUSTOM';
    mitBadge.textContent = ml;
    mitBadge.className = 'badge ' + (ac.MitigationProfile === 'valorant_pubg' ? 'badge-emerald' : 'badge-cyan');
  }
  const uacBadge = document.getElementById('ggosUacBadge');
  if (uacBadge) {
    uacBadge.textContent = ac.UacEnabled ? 'UAC ATIVADO' : 'UAC DESATIVADO (GGOS)';
    uacBadge.className = 'badge ' + (ac.UacEnabled ? 'badge-cyan' : 'badge-amber');
  }

  // 2. Feature Toggles
  renderGgosToggleGrid('ggosFeaturesGrid', data.Features || []);

  // 3. Advanced: Win32PrioritySeparation selector
  const curHex = (boot.Win32PriorityHex || '0x26').toUpperCase();
  const w32Badge = document.getElementById('ggosWin32Badge');
  if (w32Badge) w32Badge.textContent = 'Atual: ' + curHex;

  const w32Presets = [
    { hex: '0x26', lbl: 'Curto • Variável 3:1 (Padrão ggOS)' },
    { hex: '0x28', lbl: 'Curto • Fixo (Menor variância FPS)' },
    { hex: '0x25', lbl: 'Curto • Variável 2:1' },
    { hex: '0x24', lbl: 'Curto • Variável 1:1' },
    { hex: '0x16', lbl: 'Longo • Variável 3:1' },
    { hex: '0x18', lbl: 'Longo • Fixo (Estabilidade)' },
    { hex: '0x15', lbl: 'Longo • Variável 2:1' },
    { hex: '0x14', lbl: 'Longo • Variável 1:1' },
    { hex: '0x55FFFFFF', lbl: 'Avançado (Não doc. ggOS)' },
    { hex: '0xFFF55555', lbl: 'Avançado (Não doc. ggOS)' },
    { hex: '0xFFFF3F91', lbl: 'Avançado (Não doc. ggOS)' },
    { hex: '0xFFFFF311', lbl: 'Avançado (Não doc. ggOS)' }
  ];
  const w32Grid = document.getElementById('ggosWin32Grid');
  if (w32Grid) {
    w32Grid.innerHTML = w32Presets.map(p => `
      <button class="ggos-w32-btn ${curHex === p.hex.toUpperCase() ? 'active' : ''}" onclick="setGgosWin32Ps('${p.hex}')">
        <div class="w32-hex">${p.hex}</div>
        <div class="w32-lbl">${escapeHtml(p.lbl)}</div>
      </button>
    `).join('');
  }

  // Boot & TCP Autotuning Controls
  const bootHost = document.getElementById('ggosBootControls');
  if (bootHost) {
    bootHost.innerHTML = `
      <div class="ggos-boot-row">
        <div>
          <strong>Timers Sintéticos (UsePlatformTick)</strong>
          <div class="muted-xs">Atual: <strong>${boot.UsePlatformTick ? 'Desativados (UsePlatformTick=Yes • ggOS)' : 'Ativados (Padrão Windows)'}</strong></div>
        </div>
        <div style="display:flex;gap:6px">
          <button class="btn ${boot.UsePlatformTick ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('platformtick','yes')">Desativar (ggOS)</button>
          <button class="btn ${!boot.UsePlatformTick ? 'btn-secondary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('platformtick','no')">Ativar (Windows)</button>
        </div>
      </div>
      <div class="ggos-boot-row">
        <div>
          <strong>Política TscSyncPolicy</strong>
          <div class="muted-xs">Atual: <strong>${escapeHtml((boot.TscSyncPolicy || 'default').toUpperCase())}</strong></div>
        </div>
        <div style="display:flex;gap:6px">
          <button class="btn ${boot.TscSyncPolicy === 'default' ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('tscsync','default')">Padrão</button>
          <button class="btn ${boot.TscSyncPolicy === 'enhanced' ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('tscsync','enhanced')">Enhanced (+FPS)</button>
          <button class="btn ${boot.TscSyncPolicy === 'legacy' ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('tscsync','legacy')">Legacy (+Input)</button>
        </div>
      </div>
      <div class="ggos-boot-row">
        <div>
          <strong>Menu de Boot (BootMenuPolicy)</strong>
          <div class="muted-xs">Atual: <strong>${boot.BootMenuPolicy === 'legacy' ? 'Legado (Tela Preta F8)' : 'Padrão (Moderno)'}</strong></div>
        </div>
        <div style="display:flex;gap:6px">
          <button class="btn ${boot.BootMenuPolicy === 'legacy' ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('bootmenu','legacy')">Legado</button>
          <button class="btn ${boot.BootMenuPolicy !== 'legacy' ? 'btn-secondary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('bootmenu','standard')">Padrão</button>
        </div>
      </div>
      <div class="ggos-boot-row">
        <div>
          <strong>TCP Autotuning (netsh)</strong>
          <div class="muted-xs">Atual: <strong>${boot.TcpAutotuning === 'disabled' ? 'Desativado' : 'Normal (Padrão)'}</strong></div>
        </div>
        <div style="display:flex;gap:6px">
          <button class="btn ${boot.TcpAutotuning !== 'disabled' ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('autotuning','normal')">Normal (Padrão)</button>
          <button class="btn ${boot.TcpAutotuning === 'disabled' ? 'btn-secondary' : 'btn-ghost'} btn-sm" onclick="applyGgosBoot('autotuning','disabled')">Desativar</button>
        </div>
      </div>
    `;
  }

  // UI Tweaks list
  const uiHost = document.getElementById('ggosUiGrid');
  if (uiHost) {
    uiHost.innerHTML = (data.UiTweaks || []).map(t => `
      <div class="ggos-ui-row">
        <div style="min-width:0">
          <strong style="font-size:13px">${escapeHtml(t.Name)}</strong>
          <div class="muted-xs">${escapeHtml(t.StatusText)}</div>
        </div>
        <label class="switch-wrap">
          <input type="checkbox" ${t.IsActive ? 'checked' : ''} onchange="toggleGgosItem('${escapeJsAttr(t.Id)}', this.checked)" />
          <span class="slider"></span>
        </label>
      </div>
    `).join('');
  }

  // Advanced Toggles Grid
  renderGgosToggleGrid('ggosAdvancedGrid', data.Advanced || []);

  // 4. Troubleshooting Grid
  const trGrid = document.getElementById('ggosTroubleshootGrid');
  if (trGrid) {
    const fixes = [
      {
        action: 'high_temps', badge: 'ENERGIA / CPU', title: 'Temperaturas Altas em Idle (Restaurar ACPI)',
        desc: 'Reativa ACPI\\ACPI000C, ACPI\\PNP0C14, WmiAcpi e acpipagr para permitir que o processador reduza consumo/temperatura quando ocioso.',
        btn: 'Restaurar Economia ACPI', cls: 'btn-primary'
      },
      {
        action: 'netflix_patch', badge: data.NetflixPatchActive ? 'PATCH ATIVO (Start=2)' : 'DRM / STREAMING', title: 'Patch Netflix / Prime Video DRM (PEAUTH)',
        desc: 'Alterna o serviço PEAUTH para Automático (Start=2), corrigindo erros de reprodução DRM no app Netflix e navegadores.',
        btn: data.NetflixPatchActive ? 'Voltar PEAUTH para Manual' : 'Ativar Patch Netflix', cls: 'btn-secondary'
      },
      {
        action: 'reset_search', badge: 'PESQUISA', title: 'Redefinir Pesquisa do Windows',
        desc: 'Encerra SearchApp/SearchUI e limpa caches corrompidos da caixa de pesquisa do Menu Iniciar (sem precisar reiniciar).',
        btn: 'Redefinir Pesquisa', cls: 'btn-secondary'
      },
      {
        action: 'reregister_vc', badge: 'DLLs / MÍDIA', title: 'Re-registrar DLLs de Mídia & Sistema (regsvr32)',
        desc: 'Re-registra ntdll.dll, msdxm.ocx, dxmasf.dll, wmp.dll e wmpdxm.dll (script reregistrar-msvcp.ps1 do ggOS).',
        btn: 'Re-registrar DLLs', cls: 'btn-ghost'
      },
      {
        action: 'reset_net_settings', badge: 'REDE', title: 'Redefinir Configurações de Rede (ggOS)',
        desc: 'Executa netsh winsock reset, ipv4/ipv6 reset, ipconfig release/renew e flushdns para corrigir quedas ou erro de internet.',
        btn: 'Resetar Pilha de Rede', cls: 'btn-secondary'
      },
      {
        action: 'reset_net_adapters', badge: 'REDE / DEVCON', title: 'Reinstalar Adaptadores de Rede (devcon)',
        desc: 'Remove e re-escaneia todas as placas de rede (=net) via devcon para destravar drivers de rede com problema.',
        btn: 'Redefinir Adaptadores', cls: 'btn-danger'
      },
      {
        action: 'cleanup_ghosts', badge: 'DISPOSITIVOS', title: 'Limpar Dispositivos Fantasmas (DeviceCleanup)',
        desc: 'Remove registros antigos de periféricos USB, monitores e drivers desconectados que poluem o registro e atrasam o boot.',
        btn: 'Limpar Fantasmas Agora', cls: 'btn-primary'
      },
      {
        action: 'open_directx', badge: 'RUNTIME', title: 'Instalar / Reparar DirectX (Jun 2010)',
        desc: 'Abre o instalador DirectX Setup.exe da pasta Suporte para corrigir erros de d3dx9_43.dll / XINPUT em jogos.',
        btn: 'Abrir DirectX Setup', cls: 'btn-ghost'
      }
    ];
    trGrid.innerHTML = fixes.map(f => `
      <div class="tweak-card">
        <div>
          <div class="rec-tags"><span class="badge badge-cyan">${escapeHtml(f.badge)}</span></div>
          <div class="tweak-title">${escapeHtml(f.title)}</div>
          <p class="tweak-desc">${escapeHtml(f.desc)}</p>
        </div>
        <div class="tweak-foot">
          <button class="btn ${f.cls} btn-sm" onclick="runGgosTroubleshoot('${f.action}')">${escapeHtml(f.btn)}</button>
        </div>
      </div>
    `).join('');
  }

  // 5. Setup & 16 Portable Tools
  renderGgosToolsGrid('ggosSetupGrid', data.SetupItems || [], '');
  renderGgosToolsGrid('ggosOptToolsGrid', data.OptTools || [], state.ggosToolSearch || '');
}

function renderGgosToggleGrid(containerId, items) {
  const el = document.getElementById(containerId);
  if (!el) return;
  el.innerHTML = items.map(t => `
    <div class="tweak-card ${t.IsActive ? 'applied' : ''}">
      <div>
        <div class="tweak-top">
          <div>
            <div class="rec-tags">
              <span class="badge ${t.Safety === 'Seguro' ? 'badge-emerald' : t.Safety === 'Moderado' ? 'badge-amber' : 'badge-rose'}">${escapeHtml(t.Safety)}</span>
              <span class="badge">${escapeHtml(t.Category)}</span>
              ${t.RequiresReboot ? '<span class="badge">REINÍCIO</span>' : ''}
            </div>
            <div class="tweak-title">${escapeHtml(t.Name)}</div>
          </div>
          <label class="switch-wrap">
            <input type="checkbox" ${t.IsActive ? 'checked' : ''} onchange="toggleGgosItem('${escapeJsAttr(t.Id)}', this.checked)" />
            <span class="slider"></span>
          </label>
        </div>
        <p class="tweak-desc">${escapeHtml(t.Description)}</p>
      </div>
      <div class="tweak-tech mono">${escapeHtml(t.TechNote)}</div>
      <div class="tweak-foot">
        <span>Estado: <strong>${escapeHtml(t.StatusText)}</strong></span>
        <span class="${t.IsActive ? 'emerald-text' : ''}">${t.IsActive ? '● ' + escapeHtml(t.ActiveLabel) : '○ ' + escapeHtml(t.InactiveLabel)}</span>
      </div>
    </div>
  `).join('');
}

function renderGgosToolsGrid(containerId, items, query) {
  const el = document.getElementById(containerId);
  if (!el) return;
  const q = (query || '').toLowerCase().trim();
  const filtered = q ? items.filter(t => (t.Name + ' ' + t.Category + ' ' + t.Description).toLowerCase().includes(q)) : items;
  if (filtered.length === 0) {
    el.innerHTML = '<p class="muted-sm">Nenhuma ferramenta encontrada com esse filtro.</p>';
    return;
  }
  el.innerHTML = filtered.map(t => `
    <div class="ggos-tool-card">
      <div>
        <div class="rec-tags" style="margin-bottom:6px">
          <span class="badge">${escapeHtml(t.Category)}</span>
          ${t.Exists ? '<span class="badge badge-emerald">LOCAL</span>' : (t.Url ? '<span class="badge badge-cyan">ONLINE</span>' : '<span class="badge badge-amber">AUSENTE</span>')}
        </div>
        <strong style="font-size:13.5px;display:block;margin-bottom:4px">${escapeHtml(t.Name)}</strong>
        <div class="muted-xs" style="line-height:1.45">${escapeHtml(t.Description)}</div>
      </div>
      <div class="ggos-tool-foot">
        <button class="btn ${t.Exists ? 'btn-primary' : 'btn-ghost'} btn-sm" onclick="launchGgosTool('${escapeJsAttr(t.Id)}', false)">
          ${t.Exists ? 'Abrir' : (t.Url ? 'Abrir Site' : 'Indisponível')}
        </button>
        ${t.Exists && t.CanRunAsTi ? `<button class="btn btn-secondary btn-sm" title="Abrir como TrustedInstaller via NsudoL" onclick="launchGgosTool('${escapeJsAttr(t.Id)}', true)">TrustedInstaller</button>` : ''}
      </div>
    </div>
  `).join('');
}

async function applyGgosAntiCheat(action) {
  const res = await api('/api/ggos/anticheat', 'POST', { action });
  if (res.Data) { state.ggosStatus = res.Data; renderGgosView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function toggleGgosItem(id, enable) {
  const res = await api('/api/ggos/toggle', 'POST', { id, enable });
  if (res.Data) { state.ggosStatus = res.Data; renderGgosView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function setGgosWin32Ps(hex) {
  const res = await api('/api/ggos/win32ps', 'POST', { hex });
  if (res.Data) { state.ggosStatus = res.Data; renderGgosView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function applyGgosBoot(kind, value) {
  const res = await api('/api/ggos/boot', 'POST', { kind, value });
  if (res.Data) { state.ggosStatus = res.Data; renderGgosView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function runGgosTroubleshoot(action) {
  showToast('Executando ação...');
  const res = await api('/api/ggos/troubleshoot', 'POST', { action });
  if (res.Data) { state.ggosStatus = res.Data; renderGgosView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function launchGgosTool(id, asTrustedInstaller) {
  const res = await api('/api/ggos/launch-tool', 'POST', { id, asTrustedInstaller });
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function openExternalUrl(url) {
  const res = await api('/api/drivers/open-url', 'POST', { url });
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

function showNvidiaCleanGuideModal() {
  openModal('Como Instalar Driver NVIDIA Sem Bloat (Valorant, PUBG & CS2)', `
    <div style="line-height:1.65;font-size:13.5px">
      <p style="margin-bottom:10px">Para máximo desempenho e menor latência (sem processos Chromium, PresentMon ou overlay em segundo plano):</p>
      <ol style="padding-left:20px;display:flex;flex-direction:column;gap:8px;margin-bottom:14px">
        <li>Clique em <strong>NVCleanstall</strong> na lista abaixo para abrir o instalador limpo.</li>
        <li>Escolha a versão do driver e selecione <strong>APENAS</strong>:
          <br/>• <strong>Display Driver</strong> (Driver de Vídeo)
          <br/>• <strong>PhysX</strong>
          <br/>• <strong>HDMI Audio</strong> <em>(somente se usar som pelo cabo HDMI/DisplayPort do monitor)</em>
        </li>
        <li><strong>NÃO instale</strong> NVIDIA App, GeForce Experience, FrameView SDK, ShadowPlay ou Audio Virtual.</li>
        <li>Na tela <em>Installation Tweaks</em>, marque:
          <br/>• Disable Installer Telemetry &amp; Advertising
          <br/>• Unattended Express Installation + Perform a Clean Installation
          <br/>• Show Expert Tweaks → <strong>Disable Driver Telemetry</strong> + <strong>Enable MSI Mode</strong>
        </li>
      </ol>
      <div class="muted-xs">Dica: Você pode clicar em "Print: Configs Recomendadas NVCleanstall" para abrir a imagem de referência da pasta Setup.</div>
    </div>
  `, [
    { label: 'Abrir NVCleanstall', cls: 'btn-primary', onClick: () => { closeModal(); launchGgosTool('setup_nvcleanstall', false); } },
    { label: 'Ver Imagem de Referência', cls: 'btn-secondary', onClick: () => { closeModal(); launchGgosTool('setup_nv_guide_img', false); } },
    { label: 'Fechar', cls: 'btn-ghost', onClick: closeModal }
  ], true);
}

// === COMPETITIVE AUDIO (PUBG / ALL GAMES), PCI MSI, AUTOLOGGERS, TRAY & SNAPSHOT ===
async function loadAudioStatus() {
  try {
    const data = await api('/api/audio/status');
    state.audioStatus = data;
    renderAudioView();
  } catch (err) {
    showToast('Erro ao carregar Áudio Competitivo: ' + err.message, 'err');
  }
}

function renderAudioView() {
  const a = state.audioStatus;
  if (!a) return;

  const eapoB = document.getElementById('audEapoBadge');
  if (eapoB) {
    eapoB.textContent = a.EqualizerApoInstalled ? 'Equalizer APO OK' : 'Equalizer APO Não Instalado';
    eapoB.className = 'badge ' + (a.EqualizerApoInstalled ? 'badge-emerald' : 'badge-amber');
  }
  const lmB = document.getElementById('audLoudMaxBadge');
  if (lmB) {
    lmB.textContent = a.LoudMaxInstalled ? 'LoudMax64.dll OK' : 'LoudMax64 Pendente';
    lmB.className = 'badge ' + (a.LoudMaxInstalled ? 'badge-emerald' : 'badge-amber');
  }
  const isoB = document.getElementById('audIsoBadge');
  if (isoB) {
    isoB.textContent = a.AudioIsolated ? 'audiosvchost.exe Isolado (ggOS)' : 'Áudio Padrão';
    isoB.className = 'badge ' + (a.AudioIsolated ? 'badge-cyan' : '');
  }

  const navBadge = document.getElementById('badgeAudioProfile');
  if (navBadge) {
    const map = { normal: '0 dB', pubg_boost: 'BOOST', pubg_turbo: 'TURBO', pubg_extremo: 'MAX', passos_pro: 'PRO', custom: 'CUSTOM' };
    navBadge.textContent = map[a.ActiveProfile] || 'FPS';
  }

  document.querySelectorAll('#audioPresetsGrid [data-audioprof]').forEach(btn => {
    btn.classList.toggle('active', btn.dataset.audioprof === a.ActiveProfile);
  });

  const selGm = document.getElementById('selGameModeAudio');
  if (selGm && a.GameModeAudioProfile) selGm.value = a.GameModeAudioProfile;

  const rng = document.getElementById('rngCustomPreamp');
  const lbl = document.getElementById('valCustomPreamp');
  if (rng && lbl && typeof a.CustomPreampDb === 'number') {
    rng.value = Math.round(a.CustomPreampDb);
    lbl.textContent = (a.CustomPreampDb >= 0 ? '+' : '') + a.CustomPreampDb.toFixed(1) + ' dB';
  }
}

async function installEqualizerApo() {
  const res = await api('/api/audio/install-eapo', 'POST', {});
  if (res.Data) { state.audioStatus = res.Data; renderAudioView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function deployAudioPack(openSelector) {
  const res = await api('/api/audio/deploy', 'POST', { openSelector });
  if (res.Data) { state.audioStatus = res.Data; renderAudioView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function selectAudioProfile(profile) {
  const res = await api('/api/audio/profile', 'POST', { profile });
  if (res.Data) { state.audioStatus = res.Data; renderAudioView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function applyCustomAudioProfile() {
  const preampDb = parseFloat(document.getElementById('rngCustomPreamp').value) || 8.0;
  const footstepsEq = document.getElementById('chkCustomFootsteps').checked;
  const useLimiter = document.getElementById('chkCustomLimiter').checked;
  const res = await api('/api/audio/custom', 'POST', { preampDb, footstepsEq, useLimiter, limiterThresh: 0.85 });
  if (res.Data) { state.audioStatus = res.Data; renderAudioView(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function setGameModeAudioProfile(profile) {
  const res = await api('/api/gamemode/audio', 'POST', { profile });
  if (res.Data) state.gameMode = res.Data;
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function openAudioTool(tool) {
  const res = await api('/api/audio/open-tool', 'POST', { tool });
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

function playStereoTest(mode) {
  try {
    const AudioCtx = window.AudioContext || window.webkitAudioContext;
    const ctx = new AudioCtx();
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    const pan = ctx.createStereoPanner ? ctx.createStereoPanner() : null;

    if (mode === 'footsteps') {
      osc.type = 'triangle';
      osc.frequency.setValueAtTime(2400, ctx.currentTime);
      osc.frequency.exponentialRampToValueAtTime(3800, ctx.currentTime + 0.14);
      osc.frequency.exponentialRampToValueAtTime(1800, ctx.currentTime + 0.30);
    } else {
      osc.type = 'sine';
      osc.frequency.setValueAtTime(mode === 'left' ? 440 : mode === 'right' ? 587 : 523, ctx.currentTime);
    }

    gain.gain.setValueAtTime(0.001, ctx.currentTime);
    gain.gain.exponentialRampToValueAtTime(0.18, ctx.currentTime + 0.04);
    gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.38);

    osc.connect(gain);
    if (pan) {
      pan.pan.value = mode === 'left' ? -1 : (mode === 'right' ? 1 : 0);
      gain.connect(pan);
      pan.connect(ctx.destination);
    } else {
      gain.connect(ctx.destination);
    }
    osc.start();
    osc.stop(ctx.currentTime + 0.42);
    setTimeout(() => { try { ctx.close(); } catch { } }, 500);
  } catch (err) {
    showToast('Erro no teste de áudio: ' + err.message, 'err');
  }
}

// === FULL PCI MSI MODE MANAGER ===
async function loadPciMsiDevices() {
  try {
    const list = await api('/api/drivers/msi-devices');
    state.pciMsiDevices = list || [];
    renderPciMsiTable();
  } catch { }
}

function renderPciMsiTable() {
  const tbody = document.getElementById('pciMsiTableBody');
  if (!tbody) return;
  const list = state.pciMsiDevices || [];
  if (list.length === 0) {
    tbody.innerHTML = '<tr><td colspan="4" class="muted-sm">Nenhum dispositivo PCI listado.</td></tr>';
    return;
  }
  tbody.innerHTML = list.map((d, idx) => `
    <tr>
      <td><span class="badge badge-cyan">${escapeHtml(d.Category)}</span></td>
      <td>
        <strong>${escapeHtml(d.DeviceName)}</strong>
        <div class="muted-xs mono">${escapeHtml(d.PnpDeviceId)}</div>
      </td>
      <td>
        <label class="switch-wrap">
          <input type="checkbox" ${d.MsiSupported ? 'checked' : ''} onchange="setPciMsi(${idx}, this.checked, null)" />
          <span class="slider"></span>
        </label>
      </td>
      <td>
        <select class="velox-select" onchange="setPciMsi(${idx}, null, parseInt(this.value, 10))" style="padding:5px 8px;font-size:12px">
          <option value="0" ${d.Priority === 0 ? 'selected' : ''}>Padrão</option>
          <option value="1" ${d.Priority === 1 ? 'selected' : ''}>Baixa</option>
          <option value="2" ${d.Priority === 2 ? 'selected' : ''}>Normal</option>
          <option value="3" ${d.Priority === 3 ? 'selected' : ''}>Alta (High)</option>
        </select>
      </td>
    </tr>
  `).join('');
}

async function setPciMsi(idx, enableMsi, priority) {
  const d = state.pciMsiDevices[idx];
  if (!d) return;
  const msiVal = enableMsi === null ? d.MsiSupported : enableMsi;
  const prioVal = priority === null ? d.Priority : priority;
  const res = await api('/api/drivers/msi-set', 'POST', { pnpDeviceId: d.PnpDeviceId, enableMsi: msiVal, priority: prioVal });
  if (res.Data) { state.pciMsiDevices = res.Data; renderPciMsiTable(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
  pollTelemetry();
}

// === WMI AUTOLOGGERS (ETW) ===
async function loadGgosAutologgers() {
  try {
    const list = await api('/api/ggos/autologgers');
    state.ggosAutologgers = list || [];
    renderGgosAutologgers();
  } catch { }
}

function renderGgosAutologgers() {
  const host = document.getElementById('ggosAutologgersGrid');
  if (!host) return;
  const list = state.ggosAutologgers || [];
  if (list.length === 0) {
    host.innerHTML = '<p class="muted-sm">Nenhum WMI Autologger gerenciado encontrado.</p>';
    return;
  }
  host.innerHTML = list.map(a => `
    <div class="ggos-ui-row">
      <div style="min-width:0">
        <strong style="font-size:12.5px" class="mono">${escapeHtml(a.Name)}</strong>
        <div class="muted-xs">${escapeHtml(a.Description)}</div>
      </div>
      <label class="switch-wrap">
        <input type="checkbox" ${!a.Enabled ? 'checked' : ''} title="Marcado = Desativado (Otimizado ggOS)" onchange="toggleAutologger('${escapeJsAttr(a.Name)}', !this.checked)" />
        <span class="slider"></span>
      </label>
    </div>
  `).join('');
}

async function toggleAutologger(name, enable) {
  const res = await api('/api/ggos/autologgers/set', 'POST', { name, enable });
  if (res.Data) { state.ggosAutologgers = res.Data; renderGgosAutologgers(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
  pollTelemetry();
}

async function applyAllAutologgers(disableAll) {
  const res = await api('/api/ggos/autologgers/all', 'POST', { disableAll });
  if (res.Data) { state.ggosAutologgers = res.Data; renderGgosAutologgers(); }
  showToast(res.Message, res.Success ? 'ok' : 'err');
  pollTelemetry();
}

// === PENDING REBOOT, TRAY AUTOSTART & SNAPSHOT EXPORT/IMPORT ===
function openPendingRebootModal() {
  const reasons = state.pendingRebootReasons || [];
  const items = reasons.map(r => `<li><strong>${escapeHtml(r)}</strong></li>`).join('');
  openModal('Reinicialização Pendente', `
    <p class="muted-sm" style="margin-bottom:10px">As seguintes alterações aplicadas nesta sessão só entram em vigor completamente após reiniciar o Windows:</p>
    <ul class="insight-list" style="margin-bottom:14px">${items || '<li>Ajustes de sistema aplicados</li>'}</ul>
    <p class="muted-xs">Salve qualquer trabalho aberto antes de reiniciar.</p>
  `, [
    { label: 'Reiniciar Depois', cls: 'btn-ghost', onClick: closeModal },
    {
      label: 'Reiniciar PC Agora', cls: 'btn-danger', onClick: async () => {
        closeModal();
        const res = await api('/api/system/reboot', 'POST', {});
        showToast(res.Message, res.Success ? 'ok' : 'err');
      }
    }
  ]);
}

async function toggleTrayAutostart(enable) {
  const res = await api('/api/system/tray-autostart', 'POST', { enable });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (state.appSettings) {
    state.appSettings.StartWithWindows = !!enable;
    if (enable) state.appSettings.StartMinimizedToTray = true;
    renderSettingsView();
  }
}

// === APP SETTINGS (THEMES, STARTUP, UI & TELEMETRY) ===
const THEME_NAMES = {
  'ggos-dark': 'ggOS Escuro Fosco',
  'oled-black': 'Preto OLED Puro',
  'cyber-cyan': 'Cyber Azul / Neon',
  'crimson-fps': 'Crimson Esport',
  'emerald-matrix': 'Emerald Tactical',
  'clean-light': 'Claro Minimalista'
};

function restartTelemetryTimer(intervalMs) {
  const ms = Math.max(1000, Math.min(5000, parseInt(intervalMs, 10) || 1800));
  if (state.telemetryTimerId) clearInterval(state.telemetryTimerId);
  state.telemetryTimerId = setInterval(pollTelemetry, ms);
}

function applySettingsUi(s, port) {
  if (!s) return;
  const theme = s.Theme || 'ggos-dark';
  document.documentElement.setAttribute('data-theme', theme);
  try { localStorage.setItem('gg_theme', theme); } catch { }

  document.body.classList.toggle('no-animations', s.EnableAnimations === false);
  document.body.classList.toggle('compact-mode', !!s.CompactMode);
  document.body.classList.toggle('no-ambient', s.AmbientGlow === false);

  restartTelemetryTimer(s.TelemetryIntervalMs || 1800);

  const portEl = document.getElementById('settingsPortBadge');
  if (portEl && port) portEl.textContent = '127.0.0.1:' + port;

  renderSettingsView();
}

async function loadSettingsView() {
  try {
    const data = await api('/api/settings');
    if (data && data.settings) {
      state.appSettings = data.settings;
      applySettingsUi(data.settings, data.port);
      const about = document.getElementById('settingsAboutMeta');
      if (about) {
        about.textContent = `${data.version || 'gg v3.2.0'} • ${data.isAdmin ? 'Modo Administrador' : 'Usuário Padrão'} • ${data.appDir || ''}`;
      }
    }
    loadUpdateStatus();
  } catch (err) {
    showToast('Erro ao carregar configurações: ' + err.message, 'err');
  }
}

function renderSettingsView() {
  const s = state.appSettings;
  if (!s) return;

  const theme = s.Theme || 'ggos-dark';
  const badge = document.getElementById('settingsActiveThemeBadge');
  if (badge) badge.textContent = THEME_NAMES[theme] || theme;

  document.querySelectorAll('#settingsThemeGrid [data-themecard]').forEach(btn => {
    btn.classList.toggle('active', btn.dataset.themecard === theme);
  });

  const chkBoot = document.getElementById('cfgStartWithWindows');
  if (chkBoot) chkBoot.checked = !!s.StartWithWindows;
  const chkTraySafety = document.getElementById('chkStartWithWindowsTray');
  if (chkTraySafety) chkTraySafety.checked = !!s.StartWithWindows;

  const bootBadge = document.getElementById('settingsStartupBadge');
  if (bootBadge) {
    bootBadge.textContent = s.StartWithWindows
      ? (s.StartMinimizedToTray ? 'Auto-Início (Bandeja)' : 'Auto-Início (Janela)')
      : 'Manual';
    bootBadge.className = 'badge ' + (s.StartWithWindows ? 'badge-emerald' : '');
  }

  const selMode = document.getElementById('cfgStartMode');
  if (selMode) selMode.value = s.StartMinimizedToTray !== false ? 'tray' : 'window';

  const chkTimer = document.getElementById('cfgAutoTimer05');
  if (chkTimer) chkTimer.checked = !!s.AutoTimer05Ms;

  const selView = document.getElementById('cfgDefaultView');
  if (selView && s.DefaultStartView) selView.value = s.DefaultStartView;

  const chkAnim = document.getElementById('cfgEnableAnimations');
  if (chkAnim) chkAnim.checked = s.EnableAnimations !== false;

  const chkComp = document.getElementById('cfgCompactMode');
  if (chkComp) chkComp.checked = !!s.CompactMode;

  const chkGlow = document.getElementById('cfgAmbientGlow');
  if (chkGlow) chkGlow.checked = s.AmbientGlow !== false;

  const chkToast = document.getElementById('cfgShowToasts');
  if (chkToast) chkToast.checked = s.ShowToasts !== false;

  const selTel = document.getElementById('cfgTelemetryInterval');
  if (selTel) selTel.value = String(s.TelemetryIntervalMs || 1800);
}

async function selectAppTheme(themeId) {
  // Instant visual preview before roundtrip
  document.documentElement.setAttribute('data-theme', themeId);
  try { localStorage.setItem('gg_theme', themeId); } catch { }
  await updateAppSetting({ theme: themeId });
}

async function updateAppSetting(patch) {
  try {
    const res = await api('/api/settings/update', 'POST', patch);
    if (res.Data) {
      state.appSettings = res.Data;
      applySettingsUi(res.Data);
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  } catch (err) {
    showToast('Erro ao salvar configuração: ' + err.message, 'err');
  }
}

async function resetAppSettings() {
  const res = await api('/api/settings/reset', 'POST', {});
  if (res.Data) {
    state.appSettings = res.Data;
    applySettingsUi(res.Data);
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

async function openAppFolder(target) {
  const res = await api('/api/settings/open-folder', 'POST', { target });
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

// === FPS COUNTER OVERLAY HUD (ETW ZERO-INJECTION) ===
function openFpsHudCustomizer() {
  switchView('gamemode');
  switchGameTab('fpshud');
}

async function loadFpsHudStatus() {
  try {
    const st = await api('/api/fps/status');
    state.fpsHudStatus = st;
    renderFpsHudView();
  } catch (err) {
    showToast('Erro ao carregar Contador de FPS: ' + err.message, 'err');
  }
}

function renderFpsHudView() {
  const st = state.fpsHudStatus;
  if (!st) return;
  const c = st.Config || {};

  const bdg = document.getElementById('fpsHudStatusBadge');
  if (bdg) {
    bdg.textContent = st.Active ? 'ATIVO NA TELA' : 'DESATIVADO';
    bdg.className = 'badge ' + (st.Active ? 'badge-emerald' : '');
  }
  const mainBtn = document.getElementById('btnFpsHudMainToggle');
  if (mainBtn) {
    mainBtn.textContent = st.Active ? 'Ocultar Contador de FPS' : 'Ativar Contador de FPS';
    mainBtn.className = 'btn ' + (st.Active ? 'btn-danger' : 'btn-primary');
  }
  const valEl = document.getElementById('fpsHudLiveVal');
  if (valEl) valEl.textContent = st.Active ? (st.Fps > 0 ? st.Fps : '...') : '--';
  const subEl = document.getElementById('fpsHudLiveSub');
  if (subEl) {
    subEl.textContent = st.Active
      ? `${st.FrameTimeMs || 0} ms • 1% Low ${st.Low1PercentFps || '--'} • ${st.ActiveProcess || st.Source}`
      : 'Desativado (0% CPU)';
  }

  const setVal = (id, v) => { const el = document.getElementById(id); if (el && v !== undefined && v !== null) el.value = String(v); };
  const setChk = (id, v) => { const el = document.getElementById(id); if (el) el.checked = !!v; };

  setVal('fpsPos', c.Position || 'top-left');
  setVal('fpsLayout', c.Layout || 'compact');
  setVal('fpsScale', c.Scale || 'medium');
  setVal('fpsColor', c.AccentColor || 'auto');
  setVal('fpsOpacity', c.OpacityPercent || 85);
  const opLbl = document.getElementById('fpsOpacityVal');
  if (opLbl) opLbl.textContent = (c.OpacityPercent || 85) + '%';

  setChk('fpsShowFt', c.ShowFrameTime);
  setChk('fpsShowLow1', c.ShowLow1Percent);
  setChk('fpsShowGpu', c.ShowGpu);
  setChk('fpsShowCpu', c.ShowCpuRam);
  setChk('fpsShowProc', c.ShowProcessName);
  setChk('fpsHotkey', c.HotkeyEnabled);
  setChk('fpsAutoStart', c.AutoStart);
  setChk('cfgFpsHudQuick', st.Active);

  const fseWarn = document.getElementById('fpsFseWarningCard');
  if (fseWarn) fseWarn.style.display = st.FseBypassBlockingOverlay ? 'block' : 'none';
}

async function enableOverlayFullscreenCompat() {
  const res = await api('/api/display/tweak', 'POST', { id: 'disp_fse_bypass', enable: false });
  showToast(res.Success ? 'Otimizações de Tela Cheia (Flip-Model) liberadas! Reinicie o jogo ou use Tela Cheia em Janela para ver o contador.' : res.Message, res.Success ? 'ok' : 'err');
  loadFpsHudStatus();
}

async function setFpsHudEnabled(enable) {
  const res = await api('/api/fps/toggle', 'POST', { enabled: !!enable });
  if (res.Data) {
    state.fpsHudStatus = res.Data;
    renderFpsHudView();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
  pollTelemetry();
}

async function toggleFpsHudQuick() {
  const cur = state.fpsHudStatus ? !!state.fpsHudStatus.Active : (document.getElementById('btnFpsHudToggle') && document.getElementById('btnFpsHudToggle').classList.contains('btn-primary'));
  await setFpsHudEnabled(!cur);
}

async function updateFpsHudConfig(patch) {
  const res = await api('/api/fps/config', 'POST', patch);
  if (res.Data) {
    state.fpsHudStatus = res.Data;
    renderFpsHudView();
  }
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

// === SUPPORT & AUTOMATIC ERROR TELEMETRY ===
function reportClientErrorSilent(source, message, details) {
  try {
    const token = getVeloxToken();
    fetch('/api/support/report-client', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Velox-Token': token },
      body: JSON.stringify({ level: 'UI', source: String(source || 'Frontend JS'), message: String(message || 'Erro JS'), details: String(details || '') })
    }).catch(() => {});
  } catch { }
}

window.addEventListener('error', (ev) => {
  const loc = ev.filename ? `${ev.filename}:${ev.lineno}:${ev.colno}` : '';
  reportClientErrorSilent('Frontend JS', ev.message || 'Erro de script', (ev.error && ev.error.stack) ? ev.error.stack : loc);
});

window.addEventListener('unhandledrejection', (ev) => {
  const reason = ev.reason;
  const msg = reason && reason.message ? reason.message : String(reason || 'Promise rejeitada');
  const stack = reason && reason.stack ? reason.stack : '';
  reportClientErrorSilent('Frontend Promise', msg, stack);
});

async function loadSupportView() {
  try {
    const data = await api('/api/support/status');
    state.supportStatus = data;
    renderSupportView();
  } catch (err) {
    showToast('Erro ao carregar Suporte & Logs: ' + err.message, 'err');
  }
}

async function runSupportSelfTest() {
  showToast('Executando auto-diagnóstico completo do ambiente...');
  try {
    const data = await api('/api/support/selftest', 'POST', {});
    state.supportStatus = data;
    renderSupportView();
    showToast('Auto-diagnóstico concluído!', 'ok');
  } catch (err) {
    showToast('Erro no auto-diagnóstico: ' + err.message, 'err');
  }
}

function renderSupportView() {
  const d = state.supportStatus;
  if (!d) return;

  const vb = document.getElementById('supVersionBadge');
  if (vb) vb.textContent = d.appVersion || 'gg v3.1.0';
  const ob = document.getElementById('supOsBadge');
  if (ob) ob.textContent = d.osVersion || 'Windows';
  const eb = document.getElementById('supErrSummaryBadge');
  if (eb) {
    const cnt = d.errorCount || 0;
    eb.textContent = cnt === 0 ? '0 erros (saudável)' : `${cnt} erro(s) registrado(s)`;
    eb.className = 'badge ' + (cnt === 0 ? 'badge-emerald' : 'badge-rose');
  }

  const grid = document.getElementById('supportChecksGrid');
  if (grid) {
    const checks = d.checks || [];
    grid.innerHTML = checks.map(c => {
      const cls = c.Status === 'ok' ? 'badge-emerald' : (c.Status === 'err' ? 'badge-rose' : 'badge-amber');
      const lbl = c.Status === 'ok' ? 'OK' : (c.Status === 'err' ? 'FALHA' : 'ATENÇÃO');
      return `
        <div class="card" style="padding:13px 15px">
          <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:6px">
            <strong style="font-size:13.5px">${escapeHtml(c.Name)}</strong>
            <span class="badge ${cls}">${lbl}</span>
          </div>
          <div class="muted-sm">${escapeHtml(c.Message)}</div>
        </div>
      `;
    }).join('');
  }

  renderSupportErrors();
}

function setSupportFilter(flt) {
  state.supportFilter = flt;
  document.querySelectorAll('#supFilterChips .chip').forEach(b => b.classList.toggle('active', b.dataset.supfilter === flt));
  renderSupportErrors();
}

function renderSupportErrors() {
  const tbody = document.getElementById('supportErrorTableBody');
  if (!tbody) return;
  const list = (state.supportStatus && state.supportStatus.errors) ? state.supportStatus.errors : [];
  const qEl = document.getElementById('supSearchInput');
  const q = qEl ? qEl.value.trim().toLowerCase() : '';
  const flt = state.supportFilter || 'all';

  const filtered = list.filter(e => {
    if (flt === 'ERROR' && e.Level !== 'ERROR' && e.Level !== 'CRASH' && e.Level !== 'UI') return false;
    if (flt === 'WARN' && e.Level !== 'WARN') return false;
    if (flt === 'REPORT' && e.Level !== 'REPORT') return false;
    if (q) {
      const hay = `${e.Source || ''} ${e.Message || ''} ${e.Details || ''}`.toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  if (filtered.length === 0) {
    tbody.innerHTML = '<tr><td colspan="4" class="muted-sm">Nenhum erro ou relato encontrado neste filtro. Tudo funcionando normalmente!</td></tr>';
    return;
  }

  tbody.innerHTML = filtered.map(e => {
    const lvlCls = (e.Level === 'ERROR' || e.Level === 'CRASH' || e.Level === 'UI')
      ? 'badge-rose'
      : (e.Level === 'REPORT' ? 'badge-cyan' : 'badge-amber');
    const det = e.Details ? `<div class="muted-xs mono" style="white-space:pre-wrap;word-break:break-word;max-height:80px;overflow-y:auto;margin-top:4px">${escapeHtml(e.Details)}</div>` : '';
    return `
      <tr>
        <td class="mono" style="white-space:nowrap">${escapeHtml(e.Timestamp)}</td>
        <td><span class="badge ${lvlCls}">${escapeHtml(e.Level)}</span></td>
        <td class="mono">${escapeHtml(e.Source)}</td>
        <td><strong>${escapeHtml(e.Message)}</strong>${det}</td>
      </tr>
    `;
  }).join('');
}

async function submitSupportIssue() {
  const category = document.getElementById('supIssueCat').value;
  const summary = document.getElementById('supIssueSummary').value.trim();
  const details = document.getElementById('supIssueDetails').value.trim();
  if (!summary) { showToast('Escreva um resumo curto do problema primeiro.', 'err'); return; }

  const res = await api('/api/support/submit-issue', 'POST', { category, summary, details });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  if (res.Success) {
    document.getElementById('supIssueSummary').value = '';
    document.getElementById('supIssueDetails').value = '';
    if (res.Data && res.Data.reportText) {
      copyTextToClipboard(res.Data.reportText, 'Relatório copiado! Agora é só colar no chat para corrigirmos.');
    }
    loadSupportView();
  }
}

async function exportSupportReport(mode) {
  const res = await api('/api/support/export-report', 'POST', { note: '' });
  if (!res.Success || !res.Data) { showToast(res.Message || 'Erro ao exportar relatório.', 'err'); return; }
  const text = res.Data.reportText || '';
  const fname = res.Data.fileName || 'gg_diagnostico.txt';

  if (mode === 'download') {
    const blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fname;
    a.click();
    URL.revokeObjectURL(url);
    showToast('Relatório baixado (' + fname + ') e salvo em data/reports/!', 'ok');
  } else {
    copyTextToClipboard(text, 'Relatório completo copiado para a área de transferência! Cole aqui para análise.');
  }
}

function copyTextToClipboard(txt, okMsg) {
  if (navigator.clipboard && navigator.clipboard.writeText) {
    navigator.clipboard.writeText(txt).then(() => showToast(okMsg, 'ok')).catch(() => fallbackCopy(txt, okMsg));
  } else {
    fallbackCopy(txt, okMsg);
  }
}

function fallbackCopy(txt, okMsg) {
  const ta = document.createElement('textarea');
  ta.value = txt;
  ta.style.position = 'fixed';
  ta.style.opacity = '0';
  document.body.appendChild(ta);
  ta.select();
  try { document.execCommand('copy'); showToast(okMsg, 'ok'); } catch { showToast('Relatório salvo em data/reports/!', 'ok'); }
  ta.remove();
}

async function clearSupportErrors() {
  const res = await api('/api/support/clear', 'POST', {});
  showToast(res.Message, res.Success ? 'ok' : 'err');
  loadSupportView();
  pollTelemetry();
}

async function openSupportLogsFolder() {
  const res = await api('/api/support/open-logs', 'POST', {});
  showToast(res.Message, res.Success ? 'ok' : 'err');
}

// === SEAMLESS IN-PLACE APP UPDATER (HOT-SWAP + AUTO-RELOAD) ===
async function loadUpdateStatus(forceCheck = false) {
  try {
    const st = await api('/api/update/status' + (forceCheck ? '?force=1' : ''));
    const vb = document.getElementById('updVersionBadge');
    if (vb) {
      const rem = st.LatestRemoteVersion ? ` • GitHub v${st.LatestRemoteVersion}` : '';
      vb.textContent = 'v' + (st.CurrentVersion || '3.4.1') + rem;
    }
    const sb = document.getElementById('updStatusBadge');
    if (sb) {
      sb.textContent = st.UpdateAvailable
        ? (st.UpdateMode === 'github' ? `NOVA VERSÃO v${st.LatestRemoteVersion} NO GITHUB` : 'ATUALIZAÇÃO DISPONÍVEL')
        : 'ATUALIZADO';
      sb.className = 'badge ' + (st.UpdateAvailable ? 'badge-emerald' : '');
    }
    const sm = document.getElementById('updSummaryText');
    if (sm && st.Summary) sm.textContent = st.Summary;
    const inp = document.getElementById('inputUpdateUrl');
    if (inp && typeof st.UpdateUrl === 'string') inp.value = st.UpdateUrl;
    const btnTop = document.getElementById('btnApplyUpdateTop');
    if (btnTop) btnTop.style.display = st.UpdateAvailable ? 'inline-flex' : 'none';
    const btnCard = document.getElementById('btnApplyUpdateCard');
    if (btnCard) {
      btnCard.textContent = st.UpdateAvailable
        ? (st.UpdateMode === 'github' ? `Baixar & Aplicar v${st.LatestRemoteVersion}` : 'Aplicar Atualização Agora')
        : (st.HasLocalSource ? 'Recompilar & Recarregar gg' : 'Reinstalar Última Versão do GitHub');
    }
    if (forceCheck) showToast(st.UpdateAvailable ? st.Summary : 'Você já está na última versão publicada no GitHub!', st.UpdateAvailable ? 'ok' : 'info');
  } catch { }
}

async function openExternalUrl(url) {
  const res = await api('/api/drivers/open-url', 'POST', { url });
  if (!res.Success) showToast(res.Message, 'err');
}

function showUpdatingOverlayAndReconnect(oldBootId) {
  const ov = document.getElementById('loadingOverlay');
  if (ov) {
    ov.classList.remove('hidden');
    const h3 = ov.querySelector('h3');
    if (h3) h3.textContent = 'Aplicando atualização do gg... Reconectando automaticamente nesta janela!';
  }
  let tries = 0;
  const poll = async () => {
    tries++;
    try {
      const res = await fetch('/api/update/ping', { cache: 'no-store' });
      if (res.ok) {
        const d = await res.json();
        if (d && d.ok && (!oldBootId || d.bootId !== oldBootId)) {
          window.location.reload();
          return;
        }
      }
    } catch { }
    if (tries < 60) {
      setTimeout(poll, 450);
    } else {
      window.location.reload();
    }
  };
  setTimeout(poll, 900);
}

async function applyPendingUpdateNow() {
  showToast('Compilando / preparando atualização do gg...');
  try {
    const res = await api('/api/update/apply', 'POST', {});
    if (res.Success && res.Data && res.Data.restarting) {
      showToast(res.Message, 'ok');
      showUpdatingOverlayAndReconnect(res.Data.oldBootId || '');
    } else {
      showToast(res.Message || 'Nenhuma atualização encontrada.', res.Success ? 'ok' : 'err');
    }
  } catch (err) {
    showToast('Erro ao aplicar atualização: ' + err.message, 'err');
  }
}

async function uploadAndApplyUpdate(inputEl) {
  const file = inputEl && inputEl.files ? inputEl.files[0] : null;
  if (!file) return;
  showToast(`Enviando ${file.name} e aplicando atualização...`);
  try {
    const token = getVeloxToken();
    const res = await fetch('/api/update/upload?name=' + encodeURIComponent(file.name), {
      method: 'POST',
      headers: { 'X-Velox-Token': token, 'Content-Type': 'application/octet-stream' },
      body: file
    });
    const data = await res.json();
    if (data.Success && data.Data && data.Data.restarting) {
      showToast(data.Message, 'ok');
      showUpdatingOverlayAndReconnect(data.Data.oldBootId || '');
    } else {
      showToast(data.Message || 'Falha ao aplicar arquivo.', 'err');
    }
  } catch (err) {
    showToast('Erro ao enviar atualização: ' + err.message, 'err');
  } finally {
    inputEl.value = '';
  }
}

async function saveUpdateUrlConfig() {
  const url = (document.getElementById('inputUpdateUrl').value || '').trim();
  const res = await api('/api/update/set-url', 'POST', { url });
  showToast(res.Message, res.Success ? 'ok' : 'err');
  loadUpdateStatus();
}

async function applyUpdateFromUrl() {
  const url = (document.getElementById('inputUpdateUrl').value || '').trim();
  showToast('Baixando atualização da URL configurada...');
  try {
    const res = await api('/api/update/apply-url', 'POST', { url });
    if (res.Success && res.Data && res.Data.restarting) {
      showToast(res.Message, 'ok');
      showUpdatingOverlayAndReconnect(res.Data.oldBootId || '');
    } else {
      showToast(res.Message || 'Erro ao baixar atualização.', 'err');
    }
  } catch (err) {
    showToast('Erro ao atualizar pela URL: ' + err.message, 'err');
  }
}

async function exportGgSnapshot() {
  try {
    const snap = await api('/api/profiles/export');
    const blob = new Blob([JSON.stringify(snap, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    const d = new Date();
    const stamp = d.getFullYear() + String(d.getMonth() + 1).padStart(2, '0') + String(d.getDate()).padStart(2, '0');
    a.href = url;
    a.download = `gg_backup_${stamp}.gg.json`;
    a.click();
    URL.revokeObjectURL(url);
    showToast('Snapshot .gg.json exportado com sucesso!', 'ok');
  } catch (err) {
    showToast('Erro ao exportar backup: ' + err.message, 'err');
  }
}

async function importGgSnapshot(inputEl) {
  const file = inputEl && inputEl.files ? inputEl.files[0] : null;
  if (!file) return;
  try {
    const txt = await file.text();
    const obj = JSON.parse(txt);
    const res = await api('/api/profiles/import', 'POST', obj);
    if (res.Data) { state.profilesData = res.Data; renderDashboardProfiles(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
    loadOverview();
  } catch (err) {
    showToast('Arquivo .gg.json inválido: ' + err.message, 'err');
  } finally {
    inputEl.value = '';
  }
}

// === SAFETY & BACKUP ===
async function loadSafetyStatus() {
  const data = await api('/api/safety/status');
  document.getElementById('backupKeysCount').textContent = data.backupCount || 0;

  const rpEl = document.getElementById('restorePointsList');
  const rps = data.restorePoints || [];
  if (!data.isAdmin) {
    rpEl.innerHTML = '<p class="muted-sm">Eleve o gg para Modo Administrador para listar e criar Pontos de Restauração do Windows.</p>';
  } else if (rps.length === 0) {
    rpEl.innerHTML = '<p class="muted-sm">Nenhum ponto de restauração recente encontrado. Crie um agora acima!</p>';
  } else {
    rpEl.innerHTML = rps.slice(0, 6).map(r => `
      <div class="restore-row">
        <div>
          <strong>${escapeHtml(r.Description)}</strong>
          <div class="muted-xs" style="margin:2px 0 0">Sequência #${r.SequenceNumber}</div>
        </div>
        <span class="mono muted-sm">${escapeHtml(r.CreationTime)}</span>
      </div>
    `).join('');
  }

  const tbody = document.getElementById('auditTableBody');
  const logs = data.logs || [];
  if (logs.length === 0) {
    tbody.innerHTML = '<tr><td colspan="5" class="muted-sm">Nenhuma alteração registrada ainda.</td></tr>';
  } else {
    tbody.innerHTML = logs.map(l => `
      <tr>
        <td class="mono">${escapeHtml(l.Timestamp)}</td>
        <td><span class="badge badge-cyan">${escapeHtml(l.Action)}</span></td>
        <td class="mono">${escapeHtml(l.Target)}</td>
        <td>${escapeHtml(l.Details)}</td>
        <td><span class="badge ${l.Success ? 'badge-emerald' : 'badge-rose'}">${l.Success ? 'OK' : 'ERRO'}</span></td>
      </tr>
    `).join('');
  }
}

// === EVENT LISTENERS ===
document.addEventListener('DOMContentLoaded', () => {
  // Sidebar Nav
  document.querySelectorAll('.nav-item').forEach(btn => {
    btn.addEventListener('click', () => switchView(btn.dataset.view));
  });

  // Subtabs (Cleaner & Games)
  document.querySelectorAll('.subtab[data-subtab]').forEach(btn => {
    btn.addEventListener('click', () => switchSubtab(btn.dataset.subtab));
  });
  document.querySelectorAll('.subtab[data-gametab]').forEach(btn => {
    btn.addEventListener('click', () => switchGameTab(btn.dataset.gametab));
  });

  // Services & Processes controls
  document.getElementById('btnRefreshServices').addEventListener('click', loadServicesStatus);
  document.getElementById('btnTrimProcsNow').addEventListener('click', async () => {
    showToast('Enxugando processos de bloat e liberando RAM...');
    const res = await api('/api/services/trim-now', 'POST', {});
    if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
    pollTelemetry();
  });
  document.getElementById('chkSvchostGroup').addEventListener('change', async e => {
    const res = await api('/api/services/svchost', 'POST', { enable: e.target.checked });
    if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('chkBgAppsOff').addEventListener('change', async e => {
    const res = await api('/api/services/extra', 'POST', { kind: 'bg_apps', enable: e.target.checked });
    if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('chkEdgeBgOff').addEventListener('change', async e => {
    const res = await api('/api/services/extra', 'POST', { kind: 'edge_bg', enable: e.target.checked });
    if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('chkTelTasksOff').addEventListener('change', async e => {
    const res = await api('/api/services/extra', 'POST', { kind: 'telemetry_tasks', enable: e.target.checked });
    if (res.Data) { state.servicesStatus = res.Data; renderServicesView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.querySelectorAll('#svcFilterChips .chip').forEach(btn => {
    btn.addEventListener('click', () => {
      state.svcFilter = btn.dataset.svcfilter;
      renderServicesView();
    });
  });
  document.getElementById('svcSearchInput').addEventListener('input', e => {
    state.svcSearch = e.target.value;
    renderServicesView();
  });

  // Drivers & GPU controls
  document.getElementById('btnCheckDriversOnline').addEventListener('click', () => checkDriversOnline(false));
  document.getElementById('btnDownloadGpuDriver').addEventListener('click', startGpuDriverDownload);
  document.getElementById('btnCleanShaders').addEventListener('click', async () => {
    showToast('Limpando cache de shaders da GPU...');
    const res = await api('/api/drivers/clean-shaders', 'POST', {});
    if (res.Data) { state.driversStatus = res.Data; renderDriversView(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnOpenGpuPortal').addEventListener('click', async () => {
    const url = state.driversStatus && state.driversStatus.Gpu ? state.driversStatus.Gpu.OfficialPortalUrl : 'https://www.nvidia.com/Download/index.aspx?lang=br';
    const res = await api('/api/drivers/open-url', 'POST', { url });
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnInstallWuDrivers').addEventListener('click', async () => {
    const res = await api('/api/drivers/install-wu', 'POST', {});
    showToast(res.Message, res.Success ? 'ok' : 'err');
    if (res.Success) startDriverDownloadPolling(true);
  });
  document.getElementById('btnRefreshDriversList').addEventListener('click', () => loadDriversStatus(true));

  // Display & Monitor controls
  document.getElementById('btnRefreshDisplay').addEventListener('click', loadDisplayStatus);
  document.getElementById('btnResetColor').addEventListener('click', () => applyColorPreset('padrao'));
  document.getElementById('btnToggleUfo').addEventListener('click', toggleUfoTest);
  document.getElementById('btnOpenPixelTest').addEventListener('click', openDeadPixelTest);

  const pxOv = document.getElementById('pixelOverlay');
  pxOv.addEventListener('click', () => {
    pixelColorIdx = (pixelColorIdx + 1) % PIXEL_COLORS.length;
    pxOv.style.background = PIXEL_COLORS[pixelColorIdx];
  });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && pxOv.classList.contains('open')) closeDeadPixelTest();
  });

  document.getElementById('rngVibrance').addEventListener('input', e => {
    document.getElementById('valVibrance').textContent = e.target.value + '%';
  });
  document.getElementById('rngGamma').addEventListener('input', e => {
    document.getElementById('valGamma').textContent = (parseInt(e.target.value, 10) / 100).toFixed(2);
  });
  document.getElementById('rngContrast').addEventListener('input', e => {
    document.getElementById('valContrast').textContent = e.target.value + '%';
  });
  document.getElementById('rngBrightness').addEventListener('input', e => {
    document.getElementById('valBrightness').textContent = e.target.value + '%';
  });
  document.getElementById('rngWarmth').addEventListener('input', e => {
    document.getElementById('valWarmth').textContent = formatWarmthLabel(parseInt(e.target.value, 10));
  });

  document.getElementById('btnApplyCustomColor').addEventListener('click', async () => {
    const vibSupported = state.displayStatus && state.displayStatus.Color && state.displayStatus.Color.VibranceSupported;
    const res = await api('/api/display/color', 'POST', {
      gamma: parseInt(document.getElementById('rngGamma').value, 10) / 100,
      brightness: parseInt(document.getElementById('rngBrightness').value, 10),
      contrast: parseInt(document.getElementById('rngContrast').value, 10),
      warmth: parseInt(document.getElementById('rngWarmth').value, 10),
      vibrance: vibSupported ? parseInt(document.getElementById('rngVibrance').value, 10) : -1,
      preset: 'Personalizado',
      reset: false
    });
    if (res.Data && state.displayStatus) {
      state.displayStatus.Color = res.Data;
      renderDisplayView();
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });

  // Input Lag controls
  document.getElementById('btnApplyInputPack').addEventListener('click', async () => {
    const res = await api('/api/input/apply-pack', 'POST', {});
    if (res.Data) { state.inputStatus = res.Data; renderInputStatus(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnToggleTimerRes').addEventListener('click', async () => {
    const cur = state.inputStatus && state.inputStatus.Timer ? !!state.inputStatus.Timer.BoostActive : false;
    const res = await api('/api/input/timer', 'POST', { enable: !cur });
    if (res.Data && state.inputStatus) {
      state.inputStatus.Timer = res.Data;
      renderTimerUi(res.Data);
    }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });

  // Games detector controls
  document.getElementById('btnRescanGames').addEventListener('click', scanGames);
  document.querySelectorAll('#gamesFilterBar .chip').forEach(btn => {
    btn.addEventListener('click', () => {
      state.gamesFilter = btn.dataset.gfilter;
      renderGamesGrid();
    });
  });
  document.getElementById('gamesSearchInput').addEventListener('input', e => {
    state.gamesSearch = e.target.value;
    renderGamesGrid();
  });

  initPeripheralTesters();

  // Modal close
  document.getElementById('modalClose').addEventListener('click', closeModal);
  document.getElementById('modalBackdrop').addEventListener('click', e => {
    if (e.target.id === 'modalBackdrop') closeModal();
  });

  // Interactive Sidebar CPU/RAM Process Monitor
  document.getElementById('miniCpuTrigger').addEventListener('click', (e) => {
    e.stopPropagation();
    openProcessMonitor('cpu');
  });
  document.getElementById('miniRamTrigger').addEventListener('click', (e) => {
    e.stopPropagation();
    openProcessMonitor('ram');
  });
  document.getElementById('sidebarTelemetryCard').addEventListener('click', () => {
    openProcessMonitor('ram');
  });

  // Interactive Pending & Applied KPIs + Advisor Filters
  document.getElementById('btnKpiPending').addEventListener('click', openPendingCenterModal);
  document.getElementById('btnKpiApplied').addEventListener('click', () => {
    state.advisorFilter = 'done';
    renderAdvisor();
    const list = document.getElementById('recommendationsList');
    if (list) list.scrollIntoView({ behavior: 'smooth', block: 'start' });
  });
  document.querySelectorAll('#advisorFilterChips .chip').forEach(btn => {
    btn.addEventListener('click', () => {
      state.advisorFilter = btn.dataset.advfilter;
      renderAdvisor();
    });
  });

  // Clicking the sidebar pending badge opens Pending Center directly
  document.getElementById('badgePending').addEventListener('click', (e) => {
    e.stopPropagation();
    openPendingCenterModal();
  });

  // Topbar actions
  document.getElementById('btnFlushRam').addEventListener('click', async () => {
    showToast('Otimizando memória RAM em espera...');
    const res = await api('/api/memory/flush', 'POST', {});
    showToast(res.Message, res.Success ? 'ok' : 'err');
    pollTelemetry();
  });

  document.getElementById('btnRescan').addEventListener('click', async () => {
    document.getElementById('loadingOverlay').classList.remove('hidden');
    const data = await api('/api/rescan', 'POST', {});
    state.hardware = data.hardware;
    state.analysis = data.analysis;
    state.tweaks = data.tweaks || [];
    state.isAdmin = !!data.isAdmin;
    renderAllCoreViews();
    document.getElementById('loadingOverlay').classList.add('hidden');
    showToast('Diagnóstico do setup atualizado com sucesso!', 'ok');
  });

  document.getElementById('btnAdminStatus').addEventListener('click', async () => {
    if (state.isAdmin) return;
    const res = await api('/api/system/elevate', 'POST', {});
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });

  // Dashboard Smart Boost & Profiles
  document.getElementById('btnSmartBoost').addEventListener('click', runSmartBoost);
  document.getElementById('btnOpenCreateProfile').addEventListener('click', openCreateProfileModal);

  // Tweaks search
  document.getElementById('tweakSearchInput').addEventListener('input', e => {
    state.searchQuery = e.target.value;
    renderTweaks();
  });

  // Game Mode controls
  document.getElementById('btnToggleGameMode').addEventListener('click', async () => {
    const next = !(state.gameMode && state.gameMode.active);
    const res = await api('/api/gamemode/toggle', 'POST', { active: next });
    if (res.Data) { state.gameMode = res.Data; renderGameMode(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
    pollTelemetry();
  });

  document.getElementById('chkAutoDetectGame').addEventListener('change', async e => {
    const res = await api('/api/gamemode/autodetect', 'POST', { enabled: e.target.checked });
    if (res.Data) { state.gameMode = res.Data; renderGameMode(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });

  document.getElementById('btnAddGame').addEventListener('click', async () => {
    const inp = document.getElementById('inputNewGame');
    const val = inp.value.trim();
    if (!val) return;
    const res = await api('/api/gamemode/add-game', 'POST', { processName: val });
    if (res.Data) { state.gameMode = res.Data; renderGameMode(); }
    if (res.Success) inp.value = '';
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });

  // Auto-ISLC controls
  const updateIslc = async () => {
    const enabled = document.getElementById('chkAutoIslc').checked;
    const thresholdMb = parseInt(document.getElementById('selIslcThreshold').value, 10) || 2048;
    const res = await api('/api/gamemode/islc', 'POST', { enabled, thresholdMb });
    if (res.Data) { state.gameMode = res.Data; renderGameMode(); }
    showToast(res.Message, res.Success ? 'ok' : 'err');
  };
  document.getElementById('chkAutoIslc').addEventListener('change', updateIslc);
  document.getElementById('selIslcThreshold').addEventListener('change', () => {
    if (document.getElementById('chkAutoIslc').checked) updateIslc();
  });

  // Network actions
  document.getElementById('btnRunDnsBench').addEventListener('click', runDnsBenchmark);
  document.getElementById('btnOptimizeNicGaming').addEventListener('click', async () => {
    showToast('Otimizando placa de rede (EEE / Interrupt Moderation)...');
    const res = await api('/api/network/nic-optimize', 'POST', { enable: true });
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnRunJitterTest').addEventListener('click', async () => {
    const btn = document.getElementById('btnRunJitterTest');
    btn.disabled = true;
    document.getElementById('jitVerdict').textContent = 'Medindo 10 pacotes...';
    try {
      const r = await api('/api/network/jitter-test', 'POST', {});
      document.getElementById('jitAvgMs').textContent = r.avgMs + ' ms';
      document.getElementById('jitJitterMs').textContent = r.jitterMs + ' ms';
      document.getElementById('jitLossPct').textContent = r.lossPercent + '%';
      document.getElementById('jitVerdict').textContent = r.verdict;
      showToast(`Ping: ${r.avgMs} ms | Jitter: ${r.jitterMs} ms | Perda: ${r.lossPercent}% (${r.verdict})`, 'ok');
    } finally {
      btn.disabled = false;
    }
  });
  document.getElementById('btnFlushDns').addEventListener('click', async () => {
    const res = await api('/api/network/flush', 'POST', { fullReset: false });
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnResetWinsock').addEventListener('click', async () => {
    const res = await api('/api/network/flush', 'POST', { fullReset: true });
    showToast(res.Message, res.Success ? 'ok' : 'err');
  });
  document.getElementById('btnRestoreDhcpDns').addEventListener('click', async () => {
    const res = await api('/api/network/set-dns', 'POST', { dhcp: true });
    showToast(res.Message, res.Success ? 'ok' : 'err');
    if (res.Success) runDnsBenchmark();
  });

  // Cleaner actions
  document.getElementById('btnRescanJunk').addEventListener('click', scanJunk);
  document.getElementById('btnRunCleaner').addEventListener('click', async () => {
    const ids = Array.from(document.querySelectorAll('.junk-chk:checked')).map(c => c.value);
    if (ids.length === 0) { showToast('Selecione ao menos uma categoria.', 'err'); return; }
    showToast('Limpando arquivos selecionados...');
    const res = await api('/api/cleaner/run', 'POST', { ids });
    showToast(res.Message, res.Success ? 'ok' : 'err');
    scanJunk();
  });
  document.getElementById('btnRefreshStartup').addEventListener('click', loadStartup);
  document.getElementById('btnRefreshDebloat').addEventListener('click', loadDebloat);
  document.getElementById('btnRunExtremeDebloat').addEventListener('click', confirmExtremeDebloat);
  document.getElementById('btnSelectSafeDebloat').addEventListener('click', () => {
    document.querySelectorAll('.debloat-chk').forEach(c => { c.checked = c.dataset.safe === '1'; });
    updateExtremeSelectedCount();
  });
  document.getElementById('btnSelectAllDebloat').addEventListener('click', () => {
    document.querySelectorAll('.debloat-chk').forEach(c => { c.checked = true; });
    updateExtremeSelectedCount();
  });
  document.getElementById('btnClearDebloatSel').addEventListener('click', () => {
    document.querySelectorAll('.debloat-chk').forEach(c => { c.checked = false; });
    updateExtremeSelectedCount();
  });

  // ggOS Tool search
  const ggosSearch = document.getElementById('ggosToolSearch');
  if (ggosSearch) {
    ggosSearch.addEventListener('input', e => {
      state.ggosToolSearch = e.target.value;
      if (state.ggosStatus) renderGgosToolsGrid('ggosOptToolsGrid', state.ggosStatus.OptTools || [], state.ggosToolSearch);
    });
  }

  // Safety actions
  document.getElementById('btnRefreshSafety').addEventListener('click', loadSafetyStatus);
  document.getElementById('btnCreateRestore').addEventListener('click', async () => {
    const desc = document.getElementById('inputRestoreDesc').value.trim();
    showToast('Criando Ponto de Restauração do Windows (pode levar ~15s)...');
    const res = await api('/api/safety/restore-point', 'POST', { description: desc });
    showToast(res.Message, res.Success ? 'ok' : 'err');
    loadSafetyStatus();
  });
  document.getElementById('btnRevertAll').addEventListener('click', () => {
    openModal('Reverter Todas as Otimizações?', 'Esta ação restaurará todas as chaves de registro, serviços e plano de energia alterados pelo gg de volta ao padrão do Windows.', [
      { label: 'Cancelar', cls: 'btn-ghost', onClick: closeModal },
      {
        label: 'Reverter Tudo Agora', cls: 'btn-danger', onClick: async () => {
          closeModal();
          const res = await api('/api/boost/revert-all', 'POST', {});
          if (res.Data && res.Data.tweaks) {
            state.tweaks = res.Data.tweaks;
            state.analysis = res.Data.analysis;
            state.hardware = res.Data.hardware;
            renderAllCoreViews();
          }
          showToast(res.Message, res.Success ? 'ok' : 'err');
          loadSafetyStatus();
        }
      }
    ]);
  });

  // Boot app
  loadOverview();
  restartTelemetryTimer(1800);
});

