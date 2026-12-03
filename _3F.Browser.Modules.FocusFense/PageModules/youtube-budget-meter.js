(() => {
  if (window.__3fYoutubeBudgetMeterInstalled) return;
  window.__3fYoutubeBudgetMeterInstalled = true;
  let root = null;
  let blocked = false;
  let rewardGateLocked = true;
  let lastHoveredCardTitle = '';
  let lastHoveredCardAt = 0;

  const baseExemptKeywords = ['모델링', '3d', '3d max', '3d 맥스', '3ds max', '3d맥스', 'blender', '블랜더', '블렌더', 'ai made game'];
  const cardContainerSelector = 'ytd-rich-item-renderer, ytd-video-renderer, ytd-compact-video-renderer, ytd-grid-video-renderer, ytd-playlist-video-renderer, ytd-reel-item-renderer, yt-lockup-view-model, ytd-video-preview, ytd-inline-preview-renderer';
  const inlinePreviewSelector = '#inline-preview-player, ytd-video-preview, ytd-inline-preview-renderer';
  const scrollLockStyleId = 'threef-focusfense-scroll-lock-style';
  const scrollLockBannerId = 'threef-focusfense-scroll-lock-banner';
  const searchResultCardSelector = 'ytd-video-renderer, ytd-rich-item-renderer, ytd-grid-video-renderer, yt-lockup-view-model';
  const searchResultHiddenAttr = 'data-threef-youtube-budget-search-hidden';
  const searchResultMaskStyleId = 'threef-youtube-budget-search-layout-mask';
  const searchResultBeforeAttr = 'data-threef-youtube-budget-search-before';

  const normalizeTitle = (raw) => String(raw || '').normalize('NFKC').replace(/[\u200B-\u200D\uFEFF]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();

  const getAllExemptKeywords = () => {
    const dynamicKeywords = Array.isArray(window.__3fYoutubeBudgetExemptTitleKeywords) ? window.__3fYoutubeBudgetExemptTitleKeywords : [];
    return [...baseExemptKeywords, ...dynamicKeywords];
  };

  const isTitleExempt = (rawTitle) => {
    const title = normalizeTitle(rawTitle);
    if (title.length === 0) return false;
    return getAllExemptKeywords().some((keyword) => {
      const normKw = normalizeTitle(keyword);
      return normKw.length >= 2 && title.includes(normKw);
    });
  };

  const extractTitleFromNode = (node) => {
    if (!(node instanceof Element)) return '';
    const titleEl = node.querySelector('#video-title, a#video-title-link, a#video-title, .yt-lockup-metadata-view-model-wiz__title, h3');
    const text = titleEl?.textContent?.trim() || titleEl?.getAttribute?.('title')?.trim() || titleEl?.getAttribute?.('aria-label')?.trim() || '';
    if (text) return text;
    return node.getAttribute('title')?.trim() || node.getAttribute('aria-label')?.trim() || '';
  };

  const isInlineOrHoverPreview = (videoEl) => {
    if (!(videoEl instanceof Element)) return false;
    if (videoEl.closest(inlinePreviewSelector)) return true;
    const isWatchSurface = /^\/(watch|shorts|live|embed)(?:\/|$)/.test(location.pathname);
    if (!isWatchSurface) {
      if (videoEl.closest(cardContainerSelector)) return true;
      if (!videoEl.closest('#movie_player.ytd-watch-flexy')) return true;
    }
    return false;
  };

  const isVideoExempt = () => {
    const heading = document.querySelector('h1.ytd-watch-metadata yt-formatted-string,h1.title yt-formatted-string');
    const meta = document.querySelector('meta[name="title"]');
    const rawTitle = heading?.textContent || meta?.content || document.title.replace(/\s*-\s*YouTube\s*$/i, '');
    if (isTitleExempt(rawTitle)) return true;

    if (typeof window.__3fIsVideoExempt === 'function' && window.__3fIsVideoExempt !== isVideoExempt) {
      try {
        const res = window.__3fIsVideoExempt();
        if (res === true) return true;
      } catch (_) {}
    }
    return false;
  };
  window.__3fIsVideoExempt = isVideoExempt;

  const isVideoElementExempt = (videoEl) => {
    if (!videoEl) return isVideoExempt();
    if (isInlineOrHoverPreview(videoEl)) {
      const card = videoEl.closest(cardContainerSelector);
      let previewTitle = card ? extractTitleFromNode(card) : '';
      if (!previewTitle) {
        const inlineHost = videoEl.closest(inlinePreviewSelector);
        previewTitle = inlineHost ? extractTitleFromNode(inlineHost) : '';
      }
      if (!previewTitle && (Date.now() - lastHoveredCardAt) <= 10000) {
        previewTitle = lastHoveredCardTitle;
      }
      return isTitleExempt(previewTitle);
    }
    return isVideoExempt();
  };

  const hasBudgetLockFlag = () => {
    return rewardGateLocked || blocked === true ||
      document.documentElement.dataset.threefFocusFenseBudgetBlocked === 'true' ||
      document.documentElement.dataset.threefFocusFenseLeaseBlocked === 'true';
  };

  const isExemptSearchPage = () => {
    if (location.pathname.toLowerCase() !== '/results') return false;
    const query = new URLSearchParams(location.search).get('search_query') || '';
    return isTitleExempt(query);
  };

  const shouldLockFeedScroll = () => {
    if (!hasBudgetLockFlag()) return false;
    if (isYoutubeSearchResults()) return false;
    if (rewardGateLocked) return true;
    if (isExemptSearchPage()) return false;
    if (/^\/(watch|live|embed)(?:\/|$)/.test(location.pathname)) return false;
    return true;
  };

  const restoreSidebarCards = () => {
    document.querySelectorAll('[data-threef-sidebar-hidden="1"]').forEach((card) => {
      try {
        card.style.removeProperty('display');
        card.removeAttribute('data-threef-sidebar-hidden');
      } catch (_) {}
    });
  };

  const isYoutubeSearchResults = () => location.pathname.toLowerCase() === '/results';

  const restoreSearchResultCards = () => {
    document.getElementById(searchResultMaskStyleId)?.remove();
    document.querySelectorAll(`[${searchResultHiddenAttr}="1"]`).forEach((card) => {
      try {
        const before = JSON.parse(card.getAttribute(searchResultBeforeAttr) || '[]');
        if (before[0]) card.style.setProperty('display', before[0], before[1] || '');
        else card.style.removeProperty('display');
        card.removeAttribute(searchResultHiddenAttr);
        card.removeAttribute(searchResultBeforeAttr);
      } catch (_) {}
    });
  };

  const filterSearchResultCards = () => {
    if (!isYoutubeSearchResults() || !blocked) {
      restoreSearchResultCards();
      return;
    }
    let maskStyle = document.getElementById(searchResultMaskStyleId);
    if (!maskStyle) {
      maskStyle = document.createElement('style');
      maskStyle.id = searchResultMaskStyleId;
      (document.head || document.documentElement).appendChild(maskStyle);
    }
    maskStyle.textContent = '[' + searchResultHiddenAttr + '="1"]{display:none!important;pointer-events:none!important}';
    document.querySelectorAll(searchResultCardSelector).forEach((card) => {
      const allowed = isTitleExempt(extractTitleFromNode(card));
      if (allowed) {
        if (card.getAttribute(searchResultHiddenAttr) === '1') {
          try {
            const before = JSON.parse(card.getAttribute(searchResultBeforeAttr) || '[]');
            if (before[0]) card.style.setProperty('display', before[0], before[1] || '');
            else card.style.removeProperty('display');
            card.removeAttribute(searchResultHiddenAttr);
            card.removeAttribute(searchResultBeforeAttr);
          } catch (_) {}
        }
        return;
      }
      if (card.getAttribute(searchResultHiddenAttr) !== '1') {
        card.setAttribute(searchResultBeforeAttr, JSON.stringify([
          card.style.getPropertyValue('display'),
          card.style.getPropertyPriority('display')
        ]));
        card.setAttribute(searchResultHiddenAttr, '1');
      }
      try {
        const before = JSON.parse(card.getAttribute(searchResultBeforeAttr) || '[]');
        if (before[0]) card.style.setProperty('display', before[0], before[1] || '');
        else card.style.removeProperty('display');
      } catch (_) {}
    });
  };

  const clearInfiniteScrollBlock = () => {
    document.getElementById(scrollLockStyleId)?.remove();
    document.getElementById(scrollLockBannerId)?.remove();
    restoreSidebarCards();
    restoreSearchResultCards();
  };

  const filterWatchSidebarCards = () => {
    const cards = document.querySelectorAll('ytd-watch-next-secondary-results-renderer ytd-compact-video-renderer, ytd-watch-next-secondary-results-renderer yt-lockup-view-model');
    cards.forEach((card) => {
      const cardTitle = extractTitleFromNode(card);
      if (isTitleExempt(cardTitle)) {
        if (card.getAttribute('data-threef-sidebar-hidden') === '1') {
          card.style.removeProperty('display');
          card.removeAttribute('data-threef-sidebar-hidden');
        }
      } else {
        if (card.getAttribute('data-threef-sidebar-hidden') !== '1') {
          card.setAttribute('data-threef-sidebar-hidden', '1');
        }
        try {
        const before = JSON.parse(card.getAttribute(searchResultBeforeAttr) || '[]');
        if (before[0]) card.style.setProperty('display', before[0], before[1] || '');
        else card.style.removeProperty('display');
      } catch (_) {}
      }
    });
  };

  const enforceInfiniteScrollBlock = () => {
    if (!hasBudgetLockFlag()) {
      clearInfiniteScrollBlock();
      return;
    }

    let styleEl = document.getElementById(scrollLockStyleId);
    if (!styleEl) {
      styleEl = document.createElement('style');
      styleEl.id = scrollLockStyleId;
      (document.head || document.documentElement).appendChild(styleEl);
    }

    const feedLocked = shouldLockFeedScroll();
    const searchResultsPage = isYoutubeSearchResults();
    const cssText = feedLocked
      ? [
          'html, body, ytd-app { overflow-y: hidden !important; overscroll-behavior-y: none !important; }',
          'ytd-continuation-item-renderer, ytd-watch-next-secondary-results-renderer ytd-continuation-item-renderer { display: none !important; height: 0 !important; }',
          'ytd-rich-grid-renderer #contents > ytd-rich-grid-row:nth-of-type(n+2), ytd-rich-grid-renderer #contents > ytd-rich-item-renderer:nth-of-type(n+5), ytd-item-section-renderer #contents > :nth-of-type(n+4) { display: none !important; }',
        ].join('\n')
      : searchResultsPage ? '' : 'ytd-watch-next-secondary-results-renderer ytd-continuation-item-renderer { display: none !important; height: 0 !important; }';

    if (styleEl.textContent !== cssText) {
      styleEl.textContent = cssText;
    }

    if (searchResultsPage && blocked) filterSearchResultCards();
    else restoreSearchResultCards();

    if (feedLocked) {
      if (window.scrollY > 0) {
        window.scrollTo(0, 0);
      }
      if (document.body) {
        let banner = document.getElementById(scrollLockBannerId);
        if (!banner) {
          banner = document.createElement('div');
          banner.id = scrollLockBannerId;
          banner.style.cssText = 'position:fixed!important;left:16px!important;right:16px!important;bottom:16px!important;z-index:2147483645!important;padding:12px 18px!important;border-radius:12px!important;background:#181512!important;border:1px solid #d4884e!important;color:#f5efe6!important;font:600 13px/1.45 system-ui,-apple-system,sans-serif!important;text-align:center!important;box-shadow:0 8px 28px rgba(0,0,0,0.45)!important;pointer-events:auto!important;';
          banner.textContent = rewardGateLocked ? '보상 목표 3개를 모두 달성하면 YouTube 시청이 열립니다 · 지금은 전체 잠금 상태입니다' : 'FocusFense 시청 시간 소진 · 무한 스크롤 및 추가 썸네일 탐색이 차단되었습니다 (상단 검색창에서 예외 키워드 영상만 검색·시청 가능)';
          document.body.appendChild(banner);
        }
      }
      restoreSidebarCards();
    } else {
      document.getElementById(scrollLockBannerId)?.remove();
      if (/^\/watch(?:\/|$)/.test(location.pathname)) {
        filterWatchSidebarCards();
      } else {
        restoreSidebarCards();
      }
    }
  };

  // Evaluate per-video exemption when videoEl is provided so hover previews never inherit document.title
  const isBlockedNow = (videoEl = null) => {
    if (!videoEl && isYoutubeSearchResults()) return false;
    const exempt = videoEl ? isVideoElementExempt(videoEl) : isVideoExempt();
    if (exempt) return false;
    return hasBudgetLockFlag();
  };

  let playerLockOverlay = null;
  const clearVideoElBlock = (v) => {
    try {
      if (v.dataset.threefBudgetHidden === 'true') {
        v.style.visibility = '';
        delete v.dataset.threefBudgetHidden;
      }
      if (v.dataset.threefBudgetPrevMuted !== undefined) {
        v.muted = v.dataset.threefBudgetPrevMuted === 'true';
        delete v.dataset.threefBudgetPrevMuted;
      }
    } catch (_) {}
  };

  const clearPlaybackBlock = () => {
    if (playerLockOverlay && playerLockOverlay.parentElement) {
      playerLockOverlay.remove();
    }
    document.querySelectorAll('video').forEach(clearVideoElBlock);
    clearInfiniteScrollBlock();
  };

  const lockVideoEl = (v) => {
    try {
      if (!v.paused) v.pause();
      if (v.dataset.threefBudgetPrevMuted === undefined) {
        v.dataset.threefBudgetPrevMuted = String(v.muted);
      }
      if (!v.muted) v.muted = true;
      if (v.style.visibility !== 'hidden') {
        v.style.visibility = 'hidden';
        v.dataset.threefBudgetHidden = 'true';
      }
    } catch (_) {}
  };

  const enforcePlaybackBlock = () => {
    if (!hasBudgetLockFlag()) {
      clearPlaybackBlock();
      return;
    }
    document.querySelectorAll('video').forEach((v) => {
      if (isBlockedNow(v)) {
        lockVideoEl(v);
      } else {
        clearVideoElBlock(v);
      }
    });
    enforceInfiniteScrollBlock();

    const isWatchSurface = /^\/(watch|shorts|live|embed)(?:\/|$)/.test(location.pathname);
    if (!isWatchSurface || isVideoExempt()) {
      if (playerLockOverlay && playerLockOverlay.parentElement) {
        playerLockOverlay.remove();
      }
      return;
    }

    const host = document.querySelector('#movie_player.ytd-watch-flexy, .html5-video-player, ytd-reel-video-renderer[is-active] #player-container');
    if (host && !host.closest(inlinePreviewSelector)) {
      if (!playerLockOverlay) {
        playerLockOverlay = document.createElement('div');
        playerLockOverlay.id = 'threef-focusfense-player-lock';
        playerLockOverlay.style.cssText = 'position:absolute!important;inset:0!important;z-index:2147483646!important;display:flex!important;align-items:center!important;justify-content:center!important;background:rgba(15,12,24,0.96)!important;color:#f5efe6!important;font:600 15px/1.5 system-ui,-apple-system,sans-serif!important;text-align:center!important;padding:24px!important;pointer-events:auto!important;user-select:none!important;';
        playerLockOverlay.textContent = rewardGateLocked ? '보상 목표를 모두 달성할 때까지 YouTube 시청이 잠겨 있습니다.' : 'FocusFense 시청 시간이 모두 소진되었습니다 (예외 키워드 영상만 시청 가능)';
        for (const evt of ['click', 'dblclick', 'mousedown', 'mouseup', 'pointerdown', 'pointerup', 'touchstart']) {
          playerLockOverlay.addEventListener(evt, (e) => {
            e.preventDefault();
            e.stopImmediatePropagation();
          }, true);
        }
      }
      playerLockOverlay.textContent = rewardGateLocked ? '보상 목표를 모두 달성할 때까지 YouTube 시청이 잠겨 있습니다.' : 'FocusFense 시청 시간이 모두 소진되었습니다 (예외 키워드 영상만 시청 가능)';
      if (playerLockOverlay.parentElement !== host) {
        if (getComputedStyle(host).position === 'static') {
          host.style.position = 'relative';
        }
        host.appendChild(playerLockOverlay);
      }
    }
  };

  if (!HTMLMediaElement.prototype.__3fBudgetPlayPatched) {
    const origPlay = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function (...args) {
      if (isBlockedNow(this)) {
        try { this.pause(); } catch (_) {}
        lockVideoEl(this);
        enforcePlaybackBlock();
        return Promise.reject(new DOMException('FocusFense YouTube budget exceeded', 'NotAllowedError'));
      }
      return origPlay.apply(this, args);
    };
    if (typeof HTMLMediaElement.prototype.fastSeek === 'function') {
      const origFastSeek = HTMLMediaElement.prototype.fastSeek;
      HTMLMediaElement.prototype.fastSeek = function (...args) {
        if (isBlockedNow(this)) {
          lockVideoEl(this);
          enforcePlaybackBlock();
          return;
        }
        return origFastSeek.apply(this, args);
      };
    }
    HTMLMediaElement.prototype.__3fBudgetPlayPatched = true;
  }

  const isPlaybackKey = (e) => {
    const k = e.key;
    if (
      k === 'Enter' ||
      k === ' ' ||
      e.code === 'Space' ||
      k === 'k' ||
      k === 'K' ||
      k === 'j' ||
      k === 'J' ||
      k === 'l' ||
      k === 'L' ||
      k === 'ArrowRight' ||
      k === 'ArrowLeft' ||
      k === 'ArrowUp' ||
      k === 'ArrowDown' ||
      k === 'Home' ||
      k === 'End' ||
      k === ',' ||
      k === '.' ||
      k === '<' ||
      k === '>' ||
      k === 'MediaPlayPause' ||
      k === 'MediaPlay'
    ) {
      return true;
    }
    return k.length === 1 && k >= '0' && k <= '9';
  };

  const isTextEditableTarget = (target) => {
    if (!(target instanceof Element)) return false;
    if (target.closest('#movie_player, .html5-video-player, .ytp-play-button')) return false;
    return !!target.closest('input, textarea, [contenteditable="true"], ytd-searchbox');
  };

  const isDownwardScrollKey = (e) => {
    return e.key === 'ArrowDown' || e.key === 'PageDown' || e.key === 'End' || e.key === ' ' || e.key === 'Spacebar' || e.code === 'Space';
  };

  for (const keyEvt of ['keydown', 'keypress', 'keyup']) {
    window.addEventListener(keyEvt, (e) => {
      if (isTextEditableTarget(e.target)) return;
      if (shouldLockFeedScroll() && isDownwardScrollKey(e)) {
        e.preventDefault();
        e.stopImmediatePropagation();
        if (window.scrollY > 0) window.scrollTo(0, 0);
        return;
      }
      if (!isBlockedNow()) return;
      if (!isPlaybackKey(e)) return;
      e.preventDefault();
      e.stopImmediatePropagation();
      enforcePlaybackBlock();
    }, true);
  }

  window.addEventListener('wheel', (e) => {
    if (!shouldLockFeedScroll()) return;
    if (e.deltaY > 0 || window.scrollY > 0) {
      e.preventDefault();
      if (window.scrollY > 0) window.scrollTo(0, 0);
    }
  }, { capture: true, passive: false });

  window.addEventListener('touchmove', (e) => {
    if (!shouldLockFeedScroll()) return;
    e.preventDefault();
    if (window.scrollY > 0) window.scrollTo(0, 0);
  }, { capture: true, passive: false });

  window.addEventListener('scroll', () => {
    if (!shouldLockFeedScroll()) return;
    if (window.scrollY > 0) window.scrollTo(0, 0);
  }, true);

  const neutralizeBudgetPause = () => {
    if (hasBudgetLockFlag()) {
      enforcePlaybackBlock();
    } else {
      clearPlaybackBlock();
    }
  };

  const attrObserver = new MutationObserver(neutralizeBudgetPause);
  attrObserver.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ['data-threef-focus-fense-budget-blocked', 'data-threef-focus-fense-lease-blocked']
  });

  const format = (ms, showSeconds = false) => {
    const safeMs = Math.max(0, Number(ms || 0));
    const totalSeconds = Math.floor(safeMs / 1000);
    const minutes = Math.floor(totalSeconds / 60);
    const seconds = totalSeconds % 60;
    if (minutes === 0) return `${seconds}초`;
    const hours = Math.floor(minutes / 60);
    if (hours > 0) return `${hours}시간 ${minutes % 60}분`;
    return showSeconds && seconds > 0 ? `${minutes}분 ${seconds}초` : `${minutes}분`;
  };

  const mount = () => {
    if (!location.pathname.startsWith('/watch') && !/^\/(shorts|live|embed)\//.test(location.pathname)) {
      root?.remove(); root = null; return;
    }
    const fullscreen = document.fullscreenElement;
    const target = fullscreen
      ? (fullscreen.matches?.('video') ? fullscreen.parentElement : fullscreen)
      : document.querySelector('ytd-watch-flexy #secondary-inner')
        || document.querySelector('ytd-watch-flexy #below')
        || document.querySelector('ytd-reel-video-renderer')?.parentElement;
    if (!target) { root?.remove(); root = null; return; }
    if (!root || !root.isConnected) {
      root = document.createElement('section');
      root.id = 'threef-focusfense-youtube-budget';
      root.style.cssText = 'position:relative!important;inset:auto!important;z-index:1;display:block;box-sizing:border-box;width:100%;max-width:100%;max-height:none;overflow:visible;margin:0 0 14px;padding:12px 14px;border:1px solid #d7c8ff;border-radius:14px;background:linear-gradient(120deg,#faf7ff,#f3f0ff);color:#26164b;font:13px/1.45 system-ui,sans-serif;box-shadow:0 3px 14px #38206b30;';
      const el = (tag, text, attrs = {}) => {
        const node = document.createElement(tag);
        if (text) node.textContent = text;
        for (const [key, value] of Object.entries(attrs)) node.setAttribute(key, value);
        return node;
      };
      const top = el('div'); top.style.cssText = 'display:flex;align-items:center;justify-content:space-between;gap:12px';
      const heading = el('strong', 'FocusFense 시청 시간'); heading.style.fontSize = '15px';
      const sync = el('span', '', { 'data-sync': '' }); sync.style.cssText = 'font-size:12px;color:#695d7f';
      top.append(heading, sync);
      const grid = el('div'); grid.style.cssText = 'display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-top:11px';
      const metric = (label, valueAttr, barAttr) => {
        const box = el('div');
        const cap = el('div', label); cap.style.cssText = 'font-size:11px;color:#695d7f';
        const val = el('div', '', { [valueAttr]: '' }); val.style.cssText = 'font-size:14px;font-weight:700;margin-top:2px';
        const track = el('div'); track.style.cssText = 'height:6px;background:#e7defc;border-radius:999px;overflow:hidden;margin-top:6px';
        const bar = el('div', '', { [barAttr]: '' }); bar.style.cssText = 'height:100%;width:0;background:#7650d8;transition:width .2s';
        track.append(bar); box.append(cap, val, track); return box;
      };
      grid.append(metric('오늘 누적', 'data-daily', 'data-dailybar'), metric('최근 1시간', 'data-hourly', 'data-hourlybar'));
      const rem = el('div', '', { 'data-remaining': '' }); rem.style.cssText = 'font-size:21px;font-weight:700;margin-top:6px';
      const src = el('div', '', { 'data-source': '' }); src.style.cssText = 'font-size:11px;color:#695d7f;margin-top:2px';
      root.append(top, rem, src, grid);
    }
    const grid = root.querySelector('div[style*="display:grid"]');
    const heading = root.querySelector('strong');
    const source = root.querySelector('[data-source]');
    if (fullscreen) {
      if (grid) grid.hidden = true;
      if (heading) heading.hidden = true;
      if (source) source.hidden = true;
      const sync = root.querySelector('[data-sync]'); if (sync) sync.hidden = true;
      root.querySelector('[data-remaining]').style.cssText = 'font-size:15px;font-weight:700;margin:0;white-space:nowrap';
    } else {
      if (grid) grid.hidden = false;
      if (heading) heading.hidden = false;
      if (source) source.hidden = false;
      const sync = root.querySelector('[data-sync]'); if (sync) sync.hidden = false;
      root.querySelector('[data-remaining]').style.cssText = 'font-size:21px;font-weight:700;margin-top:6px';
    }
    if (root.parentElement !== target) target.prepend(root);
  };
  window.__3fRefreshYoutubeBudget = mount;

  window.__3fSetYoutubeBudget = (state) => {
    if (!state || typeof state !== 'object') return;
    if (state.rewardDelayGateActive === true) rewardGateLocked = true;
    else if (state.rewardDelayGateActive === false) rewardGateLocked = false;
    const exempt = isVideoExempt();
    const rawExceeded = rewardGateLocked || state.exceeded === true;
    blocked = rawExceeded;
    document.documentElement.dataset.threefFocusFenseBudgetBlocked = rawExceeded ? 'true' : 'false';
    if (!rawExceeded) {
      document.documentElement.dataset.threefFocusFenseLeaseBlocked = 'false';
    }
    window.__3fSetYoutubeBudgetVisibility?.(rawExceeded);
    if (rawExceeded) {
      enforcePlaybackBlock();
    } else {
      clearPlaybackBlock();
    }
    mount(); if (!root) return;
    const dailyLimit = Number(state.dailyLimitMinutes || 0) * 60000;
    const hourLimit = Number(state.hourlyLimitMinutes || 0) * 60000;
    const daily = Math.max(0, Number(state.todayUsedMs || 0));
    const hour = Math.max(0, Number(state.hourUsedMs || 0));
    const remaining = Math.min(state.dailyEnabled === false ? Infinity : Math.max(0, dailyLimit - daily),
      state.hourlyEnabled === false ? Infinity : Math.max(0, hourLimit - hour));

    root.querySelector('[data-daily]').textContent = `${format(daily, true)} / ${format(dailyLimit)}`;
    root.querySelector('[data-hourly]').textContent = `${format(hour, true)} / ${format(hourLimit)}`;
    root.querySelector('[data-dailybar]').style.width = `${Math.min(100, dailyLimit ? daily / dailyLimit * 100 : 0)}%`;
    root.querySelector('[data-hourlybar]').style.width = `${Math.min(100, hourLimit ? hour / hourLimit * 100 : 0)}%`;
    root.querySelector('[data-sync]').textContent = state.syncStatus || '동기화 대기';

    if (rewardGateLocked && !exempt) {
      root.style.borderColor = '#d94645';
      root.querySelector('[data-remaining]').textContent = '보상 목표 달성 전 · YouTube 전체 잠금';
      root.querySelector('[data-remaining]').style.color = '#b91c1c';
      root.querySelector('[data-source]').textContent = '독서·AIEB 글쓰기·작업 목표를 모두 채우면 시청이 열립니다. 예외 키워드 영상은 검색 후 시청할 수 있습니다.';
      return;
    }

    if (exempt) {
      root.style.borderColor = '#10b981';
      root.querySelector('[data-remaining]').textContent = '예외 영상 · 시청 허용 (미차감)';
      root.querySelector('[data-remaining]').style.color = '#059669';
      root.querySelector('[data-source]').textContent = 'FocusFence 예외 키워드 일치 · 시청 시간 차감 및 차단이 적용되지 않습니다';
      return;
    }

    root.querySelector('[data-remaining]').style.color = '';
    root.querySelector('[data-remaining]').textContent = Number.isFinite(remaining)
      ? `남은 시간 ${format(remaining, true)}` : '시청 시간 제한 없음';
    root.querySelector('[data-source]').textContent = state.policySource === 'focusfense-shared-policy'
      ? 'FF 계정 공유 한도 기준' : 'FF 공유 한도 미설정 · Firefox 확장 기본값 (일 180분 · 시간당 10분)';
    root.style.borderColor = rawExceeded ? '#d94645' : '#d7c8ff';
    if (rewardGateLocked && !exempt) {
      root.querySelector('[data-source]').textContent = 'FF 보상 목표가 아직 완료되지 않아 일반 YouTube 재생을 잠갔습니다';
      enforcePlaybackBlock();
    } else if (rawExceeded) {
      root.querySelector('[data-source]').textContent = 'FF 시청 한도에 도달해 재생을 멈췄습니다 · ' + root.querySelector('[data-source]').textContent;
      enforcePlaybackBlock();
    } else {
      clearPlaybackBlock();
    }
  };

  for (const mediaEvt of ['play', 'playing', 'loadeddata', 'canplay', 'timeupdate', 'seeking', 'seeked']) {
    document.addEventListener(mediaEvt, (event) => {
      if (!(event.target instanceof HTMLVideoElement)) return;
      if (isBlockedNow(event.target)) {
        try { event.target.pause(); } catch (_) {}
        event.preventDefault();
        event.stopImmediatePropagation();
        lockVideoEl(event.target);
        enforcePlaybackBlock();
      } else {
        clearVideoElBlock(event.target);
      }
    }, true);
  }

  // Hover preview, infinite scroll lock, & inline player observer
  const setupHoverPreviewObserver = () => {
    const updateHoverTitle = (target) => {
      if (!(target instanceof Element)) return;
      const card = target.closest(cardContainerSelector);
      if (card) {
        const extracted = extractTitleFromNode(card);
        if (extracted) {
          lastHoveredCardTitle = extracted;
          lastHoveredCardAt = Date.now();
        }
      }
      const previewContainer = target.closest(inlinePreviewSelector);
      if (previewContainer) {
        const v = previewContainer.querySelector('video');
        if (v) {
          if (isBlockedNow(v)) {
            lockVideoEl(v);
            enforcePlaybackBlock();
          } else {
            clearVideoElBlock(v);
          }
        }
      }
    };

    for (const hoverEvt of ['pointerover', 'mouseover']) {
      document.addEventListener(hoverEvt, (e) => updateHoverTitle(e.target), true);
    }

    const previewMutationObserver = new MutationObserver((records) => {
      if (!hasBudgetLockFlag()) return;
      let sawPreviewVideo = false;
      let sawSidebarCard = false;
      let sawSearchCard = false;
      for (const r of records) {
        for (const node of r.addedNodes) {
          if (!(node instanceof Element)) continue;
          if (node.tagName === 'VIDEO' || node.matches?.(inlinePreviewSelector)) {
            sawPreviewVideo = true;
          } else if (node.querySelector?.('video, ' + inlinePreviewSelector)) {
            sawPreviewVideo = true;
          }
          if (node.closest?.('ytd-watch-next-secondary-results-renderer') || node.matches?.('ytd-compact-video-renderer, yt-lockup-view-model')) {
            sawSidebarCard = true;
          }
          if (isYoutubeSearchResults() &&
              (node.matches?.(searchResultCardSelector) || node.closest?.(searchResultCardSelector) || node.querySelector?.(searchResultCardSelector))) {
            sawSearchCard = true;
          }
          if (sawPreviewVideo && sawSidebarCard && sawSearchCard) break;
        }
        if (sawPreviewVideo && sawSidebarCard && sawSearchCard) break;
      }
      if (sawPreviewVideo) {
        enforcePlaybackBlock();
      } else if (sawSidebarCard) {
        enforceInfiniteScrollBlock();
      } else if (sawSearchCard) {
        filterSearchResultCards();
      }
    });

    const attachBodyObserver = () => {
      const target = document.body || document.documentElement;
      if (target) {
        previewMutationObserver.observe(target, { childList: true, subtree: true });
      }
    };
    if (document.readyState === 'loading') {
      document.addEventListener('DOMContentLoaded', attachBodyObserver, { once: true });
    } else {
      attachBodyObserver();
    }
    document.addEventListener('yt-navigate-finish', neutralizeBudgetPause, true);
    window.addEventListener('popstate', neutralizeBudgetPause, true);
  };
  setupHoverPreviewObserver();

  // Floating Bottom-Right Timer Pill for Pending Exemptions
  let pill = null;
  let pillMenu = null;
  let pendingData = [];

  const mountPill = () => {
    if (pill && pill.isConnected) return;
    if (!document.body) return;
    pill = document.createElement('div');
    pill.id = 'threef-focusfense-pending-pill';
    pill.style.cssText = 'position:fixed!important;bottom:16px!important;right:16px!important;z-index:2147483647;display:none;align-items:center;gap:7px;padding:7px 14px;background:#5e35b1;color:#ffffff;font:bold 12px/1.2 system-ui,-apple-system,sans-serif;border-radius:24px;cursor:pointer;box-shadow:0 4px 16px rgba(94,53,177,0.45);user-select:none;transition:transform 0.15s,box-shadow 0.15s;border:1px solid rgba(255,255,255,0.2);';
    const iconSpan = document.createElement('span');
    iconSpan.style.fontSize = '14px';
    iconSpan.textContent = '⏳';
    const textSpan = document.createElement('span');
    textSpan.id = 'threef-pending-text';
    textSpan.textContent = 'FF 예외 대기 중';
    pill.append(iconSpan, textSpan);
    pill.addEventListener('mouseenter', () => { pill.style.transform = 'scale(1.05)'; pill.style.boxShadow = '0 6px 20px rgba(94,53,177,0.6)'; });
    pill.addEventListener('mouseleave', () => { pill.style.transform = 'scale(1.0)'; pill.style.boxShadow = '0 4px 16px rgba(94,53,177,0.45)'; });

    pillMenu = document.createElement('div');
    pillMenu.id = 'threef-focusfense-pending-menu';
    pillMenu.style.cssText = 'position:fixed!important;bottom:58px!important;right:16px!important;z-index:2147483647;display:none;width:300px;background:#ffffff;border:1px solid #d7c8ff;border-radius:14px;padding:14px;box-shadow:0 8px 24px rgba(44,22,90,0.22);color:#26164b;font:13px system-ui,-apple-system,sans-serif;';

    pill.addEventListener('click', (e) => {
      e.stopPropagation();
      pillMenu.style.display = pillMenu.style.display === 'none' ? 'block' : 'none';
    });
    document.addEventListener('click', (e) => {
      if (pillMenu && !pillMenu.contains(e.target) && e.target !== pill) {
        pillMenu.style.display = 'none';
      }
    });

    document.body.appendChild(pill);
    document.body.appendChild(pillMenu);
  };

  const APPLIED_TTL_MS = 180000; // 3 minutes

  const cleanKeyword = (kw) => {
    return String(kw || '')
      .normalize('NFKC')
      .replace(/[\u200B-\u200D\uFEFF]/g, '')
      .replace(/^["']|["']$/g, '')
      .trim()
      .toLowerCase();
  };

  const renderPendingMenu = () => {
    mountPill();
    if (!pill || !pillMenu) return;

    const now = Date.now();
    const seenScheduled = new Set();
    const scheduled = [];
    for (const x of pendingData) {
      if (x && x.status === 'scheduled') {
        const norm = cleanKeyword(x.keyword);
        if (norm && !seenScheduled.has(norm)) {
          seenScheduled.add(norm);
          scheduled.push(x);
        }
      }
    }

    const seenApplied = new Set();
    const applied = [];
    for (const x of pendingData) {
      if (x && x.status === 'applied') {
        const norm = cleanKeyword(x.keyword);
        const appliedAt = Number(x.appliedAtMs || x.applyAtMs || 0);
        if (appliedAt > 0 && (now - appliedAt) >= APPLIED_TTL_MS) {
          continue;
        }
        if (norm && !seenApplied.has(norm)) {
          seenApplied.add(norm);
          applied.push(x);
        }
      }
    }

    if (scheduled.length === 0 && applied.length === 0) {
      pill.style.display = 'none';
      pillMenu.style.display = 'none';
      return;
    }

    pill.style.display = 'flex';
    if (scheduled.length > 0) {
      const first = scheduled[0];
      const remSec = Math.max(0, Math.floor(((first.applyAtMs || now) - now) / 1000));
      const m = Math.floor(remSec / 60);
      const s = remSec % 60;
      const timeStr = `${m.toString().padStart(2, '0')}:${s.toString().padStart(2, '0')}`;
      const txt = pill.querySelector('#threef-pending-text');
      const kwDisplay = String(first.keyword || '').replace(/^["']|["']$/g, '');
      if (txt) txt.textContent = `FF 예외 대기 ${timeStr} ('${kwDisplay}')`;
      pill.style.background = '#5e35b1';
    } else {
      const txt = pill.querySelector('#threef-pending-text');
      if (txt) txt.textContent = `FF 예외 적용 완료 (${applied.length}건)`;
      pill.style.background = '#10b981';
    }

    while (pillMenu.firstChild) {
      pillMenu.removeChild(pillMenu.firstChild);
    }

    const header = document.createElement('div');
    header.style.cssText = 'display:flex;align-items:center;justify-content:space-between;border-bottom:1px solid #eee;padding-bottom:8px;margin-bottom:10px';
    const hStrong = document.createElement('strong');
    hStrong.style.cssText = 'font-size:14px;color:#26164b';
    hStrong.textContent = 'FocusFence 예외 대기열';

    const rightHeaderGroup = document.createElement('div');
    rightHeaderGroup.style.cssText = 'display:flex;align-items:center;gap:6px;';

    const hBadge = document.createElement('span');
    hBadge.style.cssText = 'font-size:11px;color:#7c3aed;background:#ede9fe;padding:2px 8px;border-radius:10px';
    hBadge.textContent = '10분 지연 우회 방지';

    const closeBtn = document.createElement('span');
    closeBtn.style.cssText = 'font-size:13px;color:#9ca3af;cursor:pointer;padding:0 4px;line-height:1;font-weight:bold;';
    closeBtn.textContent = '✕';
    closeBtn.title = '닫기';
    closeBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      pillMenu.style.display = 'none';
      if (scheduled.length === 0) {
        pill.style.display = 'none';
      }
    });

    rightHeaderGroup.append(hBadge, closeBtn);
    header.append(hStrong, rightHeaderGroup);

    const desc = document.createElement('div');
    desc.style.cssText = 'font-size:11px;color:#6b7280;margin-bottom:10px;line-height:1.4';
    desc.textContent = "충동적 시청을 방지하기 위해 추가된 키워드는 10분 대기 후 적용되며, '이제 적용이 되었다!' 알림이 발송됩니다.";

    const listContainer = document.createElement('div');
    listContainer.style.cssText = 'max-height:180px;overflow-y:auto;display:flex;flex-direction:column;gap:6px';

    if (scheduled.length > 0) {
      const schedHeader = document.createElement('div');
      schedHeader.style.cssText = 'font-size:11px;font-weight:700;color:#4b5563;margin-top:4px';
      schedHeader.textContent = '대기 중인 키워드';
      listContainer.appendChild(schedHeader);

      for (const it of scheduled) {
        const remSec = Math.max(0, Math.floor(((it.applyAtMs || now) - now) / 1000));
        const m = Math.floor(remSec / 60);
        const s = remSec % 60;
        const row = document.createElement('div');
        row.style.cssText = 'display:flex;align-items:center;justify-content:space-between;background:#f9fafb;border:1px solid #e5e7eb;border-radius:8px;padding:6px 10px';
        const kwSpan = document.createElement('span');
        kwSpan.style.cssText = 'font-weight:700;color:#111827';
        const rawClean = String(it.keyword || '').replace(/^["']|["']$/g, '');
        kwSpan.textContent = `"${rawClean}"`;
        const timeSpan = document.createElement('span');
        timeSpan.style.cssText = 'font-size:11px;color:#d97706;font-weight:600';
        timeSpan.textContent = `⏳ ${m}분 ${s}초 남음`;
        row.append(kwSpan, timeSpan);
        listContainer.appendChild(row);
      }
    }

    if (applied.length > 0) {
      const appHeader = document.createElement('div');
      appHeader.style.cssText = 'font-size:11px;font-weight:700;color:#4b5563;margin-top:6px';
      appHeader.textContent = '적용 완료된 키워드 (일정 시간 후 자동 소멸)';
      listContainer.appendChild(appHeader);

      for (const it of applied.slice(-3)) {
        const row = document.createElement('div');
        row.style.cssText = 'display:flex;align-items:center;justify-content:space-between;background:#ecfdf5;border:1px solid #a7f3d0;border-radius:8px;padding:6px 10px';
        const kwSpan = document.createElement('span');
        kwSpan.style.cssText = 'font-weight:700;color:#065f46';
        const rawClean = String(it.keyword || '').replace(/^["']|["']$/g, '');
        kwSpan.textContent = `"${rawClean}"`;
        const okSpan = document.createElement('span');
        okSpan.style.cssText = 'font-size:11px;color:#059669;font-weight:600';
        okSpan.textContent = '✓ 적용됨 (미차감)';
        row.append(kwSpan, okSpan);
        listContainer.appendChild(row);
      }
    }

    pillMenu.append(header, desc, listContainer);
  };
  window.__3fUpdatePendingExemptions = (list) => {
    if (Array.isArray(list)) {
      pendingData = list;
      renderPendingMenu();
    }
  };

  setInterval(() => {
    if (pendingData.length > 0) {
      renderPendingMenu();
    }
    neutralizeBudgetPause();
  }, 1000);

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', mountPill);
  } else {
    mountPill();
  }
})();


