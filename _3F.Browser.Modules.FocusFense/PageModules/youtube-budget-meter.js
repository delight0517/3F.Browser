(() => {
  const titleMatcher = window.__3fYoutubeTitleKeywordMatcher;
  if (!titleMatcher?.matches || window.__3fYoutubeBudgetMeterInstalled) return;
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
  const seeOnlyStorageKey = 'threef_youtube_see_only_allowed_v1';
  const seeOnlyStyleId = 'threef-youtube-see-only-allowed-style';
  const seeOnlyBtnId = 'threef-see-only-allowed-btn';
  const seeOnlyHomeBannerId = 'threef-youtube-focus-home-banner';

  const isSeeOnlyAllowedMode = () => {
    try { return localStorage.getItem(seeOnlyStorageKey) === '1'; } catch (_) { return false; }
  };

  const applySeeOnlyAllowedSurface = () => {
    const active = isSeeOnlyAllowedMode() || blocked === true;
    const isHome = location.pathname === '/' || location.pathname === '';
    let styleEl = document.getElementById(seeOnlyStyleId);
    if (!active) {
      styleEl?.remove();
      document.getElementById(seeOnlyHomeBannerId)?.remove();
      return;
    }
    if (!styleEl) {
      styleEl = document.createElement('style');
      styleEl.id = seeOnlyStyleId;
      (document.head || document.documentElement).appendChild(styleEl);
    }
    styleEl.textContent = [
      'ytd-reel-shelf-renderer, ytd-rich-shelf-renderer[is-shorts], ytd-reel-video-renderer, #shorts-container { display:none!important; }',
      'a[title="Shorts"], ytd-guide-entry-renderer a[href^="/shorts"], ytd-mini-guide-entry-renderer a[href^="/shorts"] { display:none!important; }',
      'ytd-browse[page-subtype="home"] #contents, ytd-browse[page-subtype="subscriptions"] #contents, ytd-browse[page-subtype="home"] #chips-wrapper { display:none!important; }',
      '[data-threef-sidebar-hidden="1"], [' + searchResultHiddenAttr + '="1"] { display:none!important; pointer-events:none!important; }'
    ].join('\n');
    if (isHome) {
      const browse = document.querySelector('ytd-browse[page-subtype="home"] #primary, ytd-browse[page-subtype="home"]');
      if (browse && !document.getElementById(seeOnlyHomeBannerId)) {
        const banner = document.createElement('div');
        banner.id = seeOnlyHomeBannerId;
        banner.style.cssText = 'margin:48px auto;max-width:560px;padding:22px 24px;border:1px solid #2c303a;border-radius:4px;background:#181a1f;color:#edf0f5;font:14px/1.6 system-ui,sans-serif;text-align:center;';
        banner.innerHTML = '<strong style="display:block;font-size:15px;color:#4f8ef7;margin-bottom:6px;">🎯 See Only Allowed Content · 검색 집중 모드</strong><span style="color:#8b929e;font-size:13px;">홈 피드·Shorts·구독 추천이 숨겨졌습니다. 상단 검색창에서 필요한 학습 키워드만 검색하세요.</span>';
        browse.prepend(banner);
      }
    } else {
      document.getElementById(seeOnlyHomeBannerId)?.remove();
    }
  };

  const syncSeeOnlyButton = () => {
    if (!document.body) return;
    if (document.fullscreenElement) {
      const existing = document.getElementById(seeOnlyBtnId);
      if (existing) existing.style.display = 'none';
      return;
    }
    let btn = document.getElementById(seeOnlyBtnId);
    if (!btn) {
      btn = document.createElement('button');
      btn.id = seeOnlyBtnId;
      btn.type = 'button';
      btn.style.cssText = 'position:fixed!important;bottom:16px!important;left:16px!important;z-index:2147483646;padding:7px 12px;border-radius:4px;border:1px solid #2C303A;font:600 12px/1.2 system-ui,sans-serif;cursor:pointer;transition:border-color .15s,background .15s;';
      btn.addEventListener('click', () => {
        const next = !isSeeOnlyAllowedMode();
        try { localStorage.setItem(seeOnlyStorageKey, next ? '1' : '0'); } catch (_) {}
        syncSeeOnlyButton();
        applySeeOnlyAllowedSurface();
        filterSearchResultCards();
        filterWatchSidebarCards();
        window.__3fFocusFenseResultFilter?.rescan?.();
      });
      document.body.appendChild(btn);
    }
    const on = isSeeOnlyAllowedMode();
    btn.style.display = 'inline-flex';
    btn.style.background = on ? '#4f8ef7' : '#181a1f';
    btn.style.color = on ? '#0f1115' : '#edf0f5';
    btn.style.borderColor = on ? '#4f8ef7' : '#2c303a';
    btn.textContent = on ? '✓ See only allowed content: ON' : 'See only allowed content';
  };

  const normalizeTitle = raw => titleMatcher.normalize(raw);

  const getAllExemptKeywords = () => {
    const dynamicKeywords = Array.isArray(window.__3fYoutubeBudgetExemptTitleKeywords) ? window.__3fYoutubeBudgetExemptTitleKeywords : [];
    return [...baseExemptKeywords, ...dynamicKeywords];
  };

  const isTitleExempt = rawTitle => titleMatcher.any(
    rawTitle,
    getAllExemptKeywords().filter(keyword => normalizeTitle(keyword).length >= 2)
  );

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

  const isWatchPage = () => /^\/(watch|live|embed)(?:\/|$)/.test(location.pathname);
  const shouldLockFeedScroll = () =>
    hasBudgetLockFlag() && !isYoutubeSearchResults() && !isWatchPage();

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
    applySeeOnlyAllowedSurface();
    syncSeeOnlyButton();
    if (!blocked && !isSeeOnlyAllowedMode()) {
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
    document.querySelectorAll(cardContainerSelector).forEach((card) => {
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

    if (feedLocked && !isVideoExempt() && !document.fullscreenElement) {
      if (window.scrollY > 0) {
        window.scrollTo(0, 0);
      }
      if (document.body) {
        let banner = document.getElementById(scrollLockBannerId);
        if (!banner) {
          banner = document.createElement('div');
          banner.id = scrollLockBannerId;
          banner.style.cssText = 'position:fixed!important;bottom:14px!important;left:50%!important;transform:translateX(-50%)!important;z-index:2147483645!important;padding:5px 12px!important;border-radius:4px!important;background:#18181b!important;border:1px solid #2C303A!important;color:#8B929E!important;font:500 11px/1.3 system-ui,-apple-system,sans-serif!important;white-space:nowrap!important;pointer-events:none!important;';
          document.body.appendChild(banner);
        }
        banner.textContent = rewardGateLocked
          ? '보상 목표 미달성 · 예외 키워드만 시청 가능'
          : 'FocusFense 시청 시간 소진 · 예외 키워드만 시청 가능';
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
    if (groupBlockedFor(videoEl)) return true;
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
    const ffLocked = hasBudgetLockFlag();
    const groupBlocked = groupBlockedFor(null);
    if (!ffLocked && !groupBlocked && groupSettings.mode !== 'groups') {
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
    if (ffLocked) enforceInfiniteScrollBlock();
    else clearInfiniteScrollBlock();

    const isWatchSurface = /^\/(watch|shorts|live|embed)(?:\/|$)/.test(location.pathname);
    const ffBlocksVideo = ffLocked && !isVideoExempt();
    if (!isWatchSurface || (!ffBlocksVideo && !groupBlocked)) {
      if (playerLockOverlay && playerLockOverlay.parentElement) {
        playerLockOverlay.remove();
      }
      return;
    }

    const host = document.querySelector('#movie_player.ytd-watch-flexy, .html5-video-player, ytd-reel-video-renderer[is-active] #player-container');
    if (host && !host.closest(inlinePreviewSelector)) {
      const reason = ffBlocksVideo ? (rewardGateLocked
        ? '보상 목표를 모두 달성할 때까지 YouTube 시청이 잠겨 있습니다.'
        : 'FocusFense 시청 시간이 모두 소진되었습니다 (예외 키워드 영상만 시청 가능)')
        : groupPolicyMessage(groupBlocked);
      if (!playerLockOverlay) {
        playerLockOverlay = document.createElement('div');
        playerLockOverlay.id = 'threef-focusfense-player-lock';
        playerLockOverlay.style.cssText = 'position:absolute!important;inset:0!important;z-index:2147483646!important;display:flex!important;align-items:center!important;justify-content:center!important;background:rgba(15,12,24,0.96)!important;color:#f5efe6!important;font:600 15px/1.5 system-ui,-apple-system,sans-serif!important;text-align:center!important;padding:24px!important;pointer-events:auto!important;user-select:none!important;';
        for (const evt of ['click', 'dblclick', 'mousedown', 'mouseup', 'pointerdown', 'pointerup', 'touchstart']) {
          playerLockOverlay.addEventListener(evt, (e) => {
            e.preventDefault();
            e.stopImmediatePropagation();
          }, true);
        }
      }
      if (playerLockOverlay.textContent !== reason) playerLockOverlay.textContent = reason;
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

  const handledMediaKeys = new Set();
  window.addEventListener('blur', () => handledMediaKeys.clear());

  const handleVideoShortcut = (event, phase) => {
    const keyId = event.code || event.key;
    if (handledMediaKeys.has(keyId)) {
      if (phase === 'keyup') handledMediaKeys.delete(keyId);
      return true;
    }
    if (phase !== 'keydown' || event.defaultPrevented || event.isComposing ||
        event.ctrlKey || event.altKey || event.metaKey || event.shiftKey ||
        !watchGroupPage()) return false;
    const target = event.target;
    if (target instanceof Element &&
        target.closest('button, a, summary, select, [role="button"], [role="slider"]')) return false;
    const pauseOnly = event.key === 'MediaPause' || event.key === 'MediaStop';
    const toggle = event.key === 'k' || event.key === ' ' || event.code === 'Space' ||
      event.key === 'MediaPlayPause';
    if (!pauseOnly && !toggle) return false;
    const video = document.querySelector('ytd-reel-video-renderer[is-active] video, #movie_player video.html5-main-video')
      ?? document.querySelector('#movie_player video');
    if (!video || video.ended || video.readyState < 2) return false;
    if (!pauseOnly && video.paused && isBlockedNow(video)) return false;
    handledMediaKeys.add(keyId);
    if (!event.repeat) {
      if (pauseOnly || !video.paused) video.pause();
      else video.play().catch(() => {});
    }
    return true;
  };

  for (const keyEvt of ['keydown', 'keypress', 'keyup']) {
    window.addEventListener(keyEvt, (e) => {
      if (e.target instanceof Element && e.target.closest('#' + displaySettingsId + ',#' + fullscreenGuideId + ',#threef-youtube-keyword-groups')) {
        if (e.key === 'Enter' || e.key === ' ' || e.code === 'Space') e.stopImmediatePropagation();
        return;
      }
      if (isTextEditableTarget(e.target)) return;
      if (handleVideoShortcut(e, keyEvt)) {
        e.preventDefault();
        e.stopImmediatePropagation();
        return;
      }
      if (shouldLockFeedScroll() && isDownwardScrollKey(e)) {
        e.preventDefault();
        e.stopImmediatePropagation();
        if (window.scrollY > 0) window.scrollTo(0, 0);
        return;
      }
      if (!isBlockedNow()) return;
      if (!isPlaybackKey(e)) return;
      // Let Chromium scroll the watch page without invoking YouTube's
      // playback shortcut while the player is locked.
      if (isWatchPage() && (isDownwardScrollKey(e) || e.key === 'ArrowUp' || e.key === 'Home')) {
        e.stopImmediatePropagation();
        return;
      }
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

  const neutralizeBudgetPause = () => enforcePlaybackBlock();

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

  const budgetRemaining = (state) => {
    const daily = Math.max(0, Number(state.todayUsedMs || 0));
    const hour = Math.max(0, Number(state.hourUsedMs || 0));
    return Math.min(
      state.dailyEnabled === false ? Infinity : Math.max(0, Number(state.dailyLimitMinutes || 0) * 60000 - daily),
      state.hourlyEnabled === false ? Infinity : Math.max(0, Number(state.hourlyLimitMinutes || 0) * 60000 - hour)
    );
  };

  const groupSettingsKey = 'threef_youtube_keyword_groups_v1';
  const groupUsageKey = 'threef_youtube_keyword_usage_v1';
  const readGroupData = (key, fallback) => {
    try { return JSON.parse(localStorage.getItem(key)) ?? fallback; }
    catch (_) { return fallback; }
  };
  const writeGroupData = (key, value) => localStorage.setItem(key, JSON.stringify(value));
  const emptyGroupSettings = { mode: 'allow', groups: [] };
  const groupChangeDelayMs = 15 * 60 * 1000;
  const appliedGroupSettings = (stored, now = Date.now()) =>
    stored.pending?.applyAt <= now ? stored.pending.settings : stored;
  const groupPolicy = ({ mode, groups }) => ({ mode, groups });
  let savedGroupSettings = readGroupData(groupSettingsKey, emptyGroupSettings);
  let groupSettings = appliedGroupSettings(savedGroupSettings);
  const editableGroupSettings = () => savedGroupSettings.pending?.settings ?? groupSettings;
  const pendingGroupChange = () => {
    const pending = savedGroupSettings.pending;
    return pending?.applyAt > Date.now() ? pending : null;
  };
  let groupUsage = readGroupData(groupUsageKey, {});
  let groupStorageError = false;
  let groupPanel = null;
  let groupStatus = null;
  let groupQueueStatus = null;
  let cancelGroupChange = null;
  let renderGroupList = () => {};
  let groupSamples = new WeakMap();
  const dayKey = () => {
    const now = new Date();
    return [now.getFullYear(), now.getMonth() + 1, now.getDate()]
      .map(value => String(value).padStart(2, '0')).join('-');
  };
  const groupTerm = value => titleMatcher.normalize(value);
  const watchGroupPage = () => /^\/(watch|shorts|live|embed)(?:\/|$)/.test(location.pathname);
  const groupVideoTitle = video => {
    if (video && isInlineOrHoverPreview(video)) {
      const card = video.closest(cardContainerSelector);
      return (card && extractTitleFromNode(card)) ||
        (Date.now() - lastHoveredCardAt <= 10000 ? lastHoveredCardTitle : '');
    }
    if (!watchGroupPage()) return '';
    const short = video?.closest('ytd-reel-video-renderer') ??
      (location.pathname.startsWith('/shorts/') ? document.querySelector('ytd-reel-video-renderer[is-active]') : null);
    const shortTitle = short?.querySelector('h2, yt-shorts-video-title-view-model')?.textContent?.trim();
    if (shortTitle) return shortTitle;
    if (short && !short.hasAttribute('is-active')) return '';
    const heading = document.querySelector('h1.ytd-watch-metadata yt-formatted-string,h1.title yt-formatted-string');
    return heading?.textContent?.trim() || document.querySelector('meta[name="title"]')?.content ||
      document.title.replace(/\s*-\s*YouTube\s*$/i, '');
  };
  const matchingGroups = (video, limitedOnly = true) => {
    if (groupSettings.mode !== 'groups') return [];
    const title = groupTerm(groupVideoTitle(video));
    if (!title) return [];
    return groupSettings.groups.filter(group => (!limitedOnly || group.mode === 'limit') &&
      group.keywords.some(keyword => titleMatcher.matches(title, keyword)));
  };
  const groupRemaining = group => Math.max(0, group.minutes * 60000 -
    (groupUsage[dayKey()]?.[group.id] ?? 0));
  const groupBlockedFor = video => matchingGroups(video).find(group => groupStorageError || groupRemaining(group) === 0);
  const groupPolicyMessage = group => groupStorageError
    ? '3F 그룹 시청 기록을 저장할 수 없어 재생을 멈췄습니다.'
    : `${group.name} 그룹의 오늘 시청 시간을 다 썼습니다. 내일 다시 볼 수 있어요.`;

  const saveGroupUsage = async (sample, milliseconds) => {
    const commit = () => {
      const stored = readGroupData(groupUsageKey, {});
      const day = stored[sample.day] ?? {};
      for (const id of sample.groups) day[id] = (day[id] ?? 0) + milliseconds;
      const recentDays = Object.keys(stored).filter(key => key !== sample.day).sort().slice(-2);
      groupUsage = Object.fromEntries(recentDays.map(key => [key, stored[key]]));
      groupUsage[sample.day] = day;
      writeGroupData(groupUsageKey, groupUsage);
    };
    try {
      if (navigator.locks) await navigator.locks.request(groupUsageKey, commit);
      else commit();
    } catch (_) {
      groupStorageError = true;
    }
    if (groupBlockedFor(sample.video)) enforcePlaybackBlock();
    renderGroupStatus();
  };

  const sampleGroupPlayback = event => {
    const video = event.target;
    if (!(video instanceof HTMLVideoElement) || groupSettings.mode !== 'groups') return;
    const prior = groupSamples.get(video);
    const now = performance.now();
    if (event.type === 'timeupdate' && prior && now - prior.time < 950) return;
    const playing = !video.paused && !video.ended && !video.seeking && video.readyState >= 2 &&
      document.visibilityState === 'visible' && !video.closest('.ad-showing, .ad-interrupting');
    const groups = playing ? matchingGroups(video).map(group => group.id) : [];
    const next = { video, day: dayKey(), url: location.href, time: now, position: video.currentTime,
      rate: video.playbackRate, groups };
    if (groups.length) groupSamples.set(video, next);
    else groupSamples.delete(video);
    if (!prior || !prior.groups.length || prior.url !== next.url || prior.day !== next.day ||
        prior.rate !== next.rate || prior.rate <= 0 || ['seeking', 'seeked', 'emptied'].includes(event.type)) return;
    const elapsed = now - prior.time;
    const mediaMs = (next.position - prior.position) * 1000 / prior.rate;
    if (elapsed <= 0 || elapsed > 4500 || mediaMs <= 0 || mediaMs > elapsed + 350) return;
    if (playing || (document.visibilityState === 'visible' &&
        !video.closest('.ad-showing, .ad-interrupting') && ['pause', 'ended', 'waiting'].includes(event.type))) {
      const duration = Math.floor(Math.min(elapsed, mediaMs));
      if (duration > 0) void saveGroupUsage(prior, duration);
    }
  };

  const syncAppliedGroups = () => {
    const next = appliedGroupSettings(savedGroupSettings);
    if (next === groupSettings) return;
    if (JSON.stringify(groupPolicy(next)) !== JSON.stringify(groupPolicy(groupSettings))) groupSamples = new WeakMap();
    groupSettings = next;
  };

  const renderGroupStatus = () => {
    if (!groupStatus) return;
    const pending = pendingGroupChange();
    const queueText = pending
      ? '변경 예약됨 · ' + format(pending.applyAt - Date.now(), true) + ' 뒤 자동 적용'
      : '';
    if (groupQueueStatus.textContent !== queueText) groupQueueStatus.textContent = queueText;
    cancelGroupChange.hidden = !pending;
    cancelGroupChange.style.display = pending ? '' : 'none';
    const groups = matchingGroups(null, false);
    const text = groupStorageError ? '그룹 설정 또는 시청 기록을 저장할 수 없습니다.'
      : groupSettings.mode === 'allow' ? '항상 허용 · 3F 그룹 한도 꺼짐'
      : groups.length ? groups.map(group => group.mode === 'allow'
        ? `${group.name} · 항상 허용`
        : `${group.name} · ${format(groupRemaining(group), true)} 남음`).join(' · ')
      : '이 영상에 해당하는 그룹이 없습니다.';
    if (groupStatus.textContent !== text) groupStatus.textContent = text;
  };

  const mountGroupSettings = () => {
    const target = !document.fullscreenElement && document.querySelector('ytd-watch-flexy #below');
    if (!target || !/^\/watch(?:\/|$)/.test(location.pathname)) {
      groupPanel?.remove();
      return;
    }
    if (!groupPanel) {
      const make = (tag, text) => {
        const node = document.createElement(tag);
        if (text) node.textContent = text;
        return node;
      };
      const label = (text, input) => {
        const wrapper = make('label', text + ' ');
        wrapper.style.cssText = 'display:grid;gap:4px;';
        wrapper.append(input);
        return wrapper;
      };
      const select = options => {
        const control = make('select');
        for (const [value, title] of options) control.add(new Option(title, value));
        return control;
      };
      const button = (text, click) => {
        const control = make('button', text);
        control.type = 'button';
        control.addEventListener('click', click);
        return control;
      };
      groupPanel = make('details');
      groupPanel.id = 'threef-youtube-keyword-groups';
      groupPanel.style.cssText = 'margin:8px 0;padding:8px 0;color:var(--yt-spec-text-primary,#edf0f5);font:13px/1.5 system-ui,sans-serif;';
      const summary = make('summary', '3F 키워드 시청 그룹');
      summary.style.cursor = 'pointer';
      groupStatus = make('div');
      groupQueueStatus = make('div');
      const mode = select([['allow', '항상 허용'], ['groups', '그룹으로 제한']]);
      const list = make('div');
      list.style.cssText = 'display:flex;gap:6px;flex-wrap:wrap;';
      const form = make('form');
      form.style.cssText = 'display:grid;gap:8px;max-width:440px;margin:8px 0;';
      const name = make('input');
      name.required = true; name.maxLength = 48; name.placeholder = '게임 제작';
      const keywords = make('textarea');
      keywords.required = true; keywords.maxLength = 1500; keywords.rows = 2;
      keywords.placeholder = 'game play, game ui, 게임 UI';
      const policy = select([['limit', '하루 한도'], ['allow', '항상 허용']]);
      const minutes = make('input');
      minutes.type = 'number'; minutes.min = '1'; minutes.max = '1440'; minutes.required = true;
      const minuteField = label('하루 한도 (분)', minutes);
      let editing = null;
      const updatePolicyField = () => { minutes.disabled = policy.value !== 'limit'; minuteField.hidden = minutes.disabled; };
      const edit = group => {
        editing = group?.id ?? null;
        name.value = group?.name ?? '';
        keywords.value = group?.keywords.join(', ') ?? '';
        policy.value = group?.mode ?? 'limit';
        minutes.value = group?.minutes ?? 30;
        updatePolicyField();
        remove.hidden = !editing;
      };
      const save = async (change, discard = false) => {
        const commit = () => {
          const stored = readGroupData(groupSettingsKey, emptyGroupSettings);
          const now = Date.now();
          const active = groupPolicy(appliedGroupSettings(stored, now));
          const draft = groupPolicy(stored.pending?.settings ?? active);
          const changed = discard ? active : change(draft);
          let next;
          if (JSON.stringify(changed) === JSON.stringify(active)) {
            next = stored.pending ? active : stored;
          } else if (JSON.stringify(changed) === JSON.stringify(draft)) {
            next = stored;
          } else {
            next = { ...active, pending: { applyAt: now + groupChangeDelayMs, settings: changed } };
          }
          if (next !== stored) writeGroupData(groupSettingsKey, next);
          savedGroupSettings = next;
          syncAppliedGroups();
          groupStorageError = false;
        };
        try {
          if (navigator.locks) await navigator.locks.request(groupSettingsKey, commit);
          else commit();
          return true;
        } catch (_) {
          groupStorageError = true;
          renderGroupStatus();
          return false;
        }
      };
      const refresh = () => {
        renderGroupList();
        renderGroupStatus();
        enforcePlaybackBlock();
      };
      const remove = button('그룹 삭제', async () => {
        const id = editing;
        if (await save(current => ({ ...current, groups: current.groups.filter(group => group.id !== id) }))) {
          edit(null); refresh();
        }
      });
      cancelGroupChange = button('예약 취소', async () => {
        if (await save(undefined, true)) {
          edit(null);
          refresh();
        }
      });
      const submit = make('button', '변경 저장 · 15분 뒤 적용');
      submit.type = 'submit';
      form.append(label('그룹 이름', name), label('키워드 (쉼표 또는 줄바꿈으로 구분)', keywords),
        label('그룹 시청 방식', policy), minuteField, submit, remove);
      policy.addEventListener('change', updatePolicyField);
      keywords.addEventListener('input', () => keywords.setCustomValidity(''));
      form.addEventListener('submit', async event => {
        event.preventDefault();
        const terms = [...new Set(keywords.value.split(/[,\n]/).map(groupTerm).filter(Boolean))];
        if (!terms.length) {
          keywords.setCustomValidity('키워드를 하나 이상 입력하세요.');
          keywords.reportValidity();
          return;
        }
        const groupName = name.value.trim();
        if (!groupName) return;
        const currentId = editing ?? crypto.randomUUID();
        const group = { id: currentId, name: groupName, keywords: terms, mode: policy.value, minutes: Number(minutes.value) || 30 };
        if (await save(current => ({ ...current, groups: current.groups.some(item => item.id === currentId)
          ? current.groups.map(item => item.id === currentId ? group : item) : [...current.groups, group] }))) {
          edit(group); refresh();
        }
      });
      mode.addEventListener('change', async () => {
        const selectedMode = mode.value;
        await save(current => ({ ...current, mode: selectedMode }));
        refresh();
      });
      const transfers = make('details');
      transfers.append(make('summary', '기존 키워드 옮기기'));
      const from = select([]);
      const term = select([]);
      const to = select([]);
      const transfer = button('이동 예약', async () => {
        const sourceId = from.value;
        const destinationId = to.value;
        const keyword = term.value;
        if (!destinationId || !keyword || sourceId === destinationId) return;
        if (await save(current => {
          const source = current.groups.find(group => group.id === sourceId);
          const destination = current.groups.find(group => group.id === destinationId);
          if (!destination || (sourceId !== 'ff-exemptions' && !source?.keywords.includes(keyword))) return current;
          return { ...current, groups: current.groups.map(group => {
            if (group.id === destinationId) return { ...group, keywords: [...new Set([...group.keywords, keyword])] };
            if (group.id === sourceId) return { ...group, keywords: group.keywords.filter(value => value !== keyword) };
            return group;
          }) };
        })) {
          if (editing === sourceId || editing === destinationId) edit(editableGroupSettings().groups.find(group => group.id === editing));
          refresh();
        }
      });
      const updateOptions = (control, options) => {
        const previous = control.value;
        control.replaceChildren(...options.map(([id, title]) => new Option(title, id)));
        if (options.some(([id]) => id === previous)) control.value = previous;
      };
      const renderTransfer = () => {
        if (!transfers.open) return;
        const groups = editableGroupSettings().groups;
        updateOptions(from, [...groups.map(group => [group.id, group.name + (group.mode === 'allow' ? ' · 항상 허용' : '')]),
          ['ff-exemptions', 'FF 예외 키워드 (복사)']]);
        const keywords = from.value === 'ff-exemptions'
          ? [...new Set(getAllExemptKeywords().map(groupTerm).filter(Boolean))]
          : groups.find(group => group.id === from.value)?.keywords ?? [];
        updateOptions(term, keywords.map(value => [value, value]));
        updateOptions(to, groups.filter(group => group.id !== from.value).map(group => [group.id, group.name]));
        transfer.disabled = !term.value || !to.value;
        transfer.textContent = from.value === 'ff-exemptions' ? '복사 예약' : '이동 예약';
      };
      from.addEventListener('change', renderTransfer);
      transfers.addEventListener('toggle', renderTransfer);
      transfers.append(label('가져올 곳', from), label('키워드', term), label('보낼 그룹', to), transfer);
      renderGroupList = () => {
        const draft = editableGroupSettings();
        mode.value = draft.mode;
        list.replaceChildren(button('새 그룹', () => { edit(null); name.focus(); }),
          ...draft.groups.map(group => button(
            `${group.name} · ${group.mode === 'allow' ? '항상 허용' : `${group.minutes}분/일`}`,
            () => { edit(group); name.focus(); })));
        renderTransfer();
      };
      groupPanel.append(summary, groupStatus, groupQueueStatus, cancelGroupChange, label('키워드 제한 방식', mode),
        make('p', '저장한 변경은 15분 뒤 적용됩니다. 대기 중 다시 저장하면 마지막 변경부터 15분을 셉니다.'),
        make('p', '그룹 한도는 매일 자정에 초기화됩니다. 여러 제한 그룹과 일치하면 남은 시간이 가장 짧은 한도가 적용됩니다. FF 시청 제한은 계속 적용됩니다.'),
        list, form, transfers);
      edit(null);
      renderGroupList();
    }
    if (groupPanel.parentElement !== target) {
      const anchor = target.querySelector('#' + displaySettingsId) ?? target.querySelector('ytd-watch-metadata');
      if (anchor?.parentElement === target) anchor.after(groupPanel);
      else target.prepend(groupPanel);
    }
    renderGroupStatus();
  };

  for (const name of ['playing', 'timeupdate', 'pause', 'ended', 'seeking', 'seeked', 'emptied', 'waiting']) {
    document.addEventListener(name, sampleGroupPlayback, true);
  }
  for (const name of ['yt-navigate-start', 'visibilitychange']) {
    document.addEventListener(name, () => { groupSamples = new WeakMap(); }, true);
  }
  window.addEventListener('storage', event => {
    if (event.key === groupSettingsKey) {
      savedGroupSettings = readGroupData(groupSettingsKey, emptyGroupSettings);
      syncAppliedGroups();
      renderGroupList();
    } else if (event.key === groupUsageKey) {
      groupUsage = readGroupData(groupUsageKey, {});
    } else return;
    renderGroupStatus();
    enforcePlaybackBlock();
  });

  const displaySettingsId = 'threef-youtube-display-settings';
  const fullscreenGuideId = 'threef-youtube-display-guide';
  const fullscreenDisplayKey = 'threef_youtube_fullscreen_display_v1';
  const fullscreenGuideKey = 'threef_youtube_fullscreen_guide_seen_v1';
  const displayOptions = [
    ['hidden', '숨기기'],
    ['fade', '3초 후 사라짐'],
    ['show', '계속 표시']
  ];

  const readDisplayPreference = (key) => {
    try { return localStorage.getItem(key); } catch (_) { return null; }
  };
  const saveDisplayPreference = (key, value) => {
    try { localStorage.setItem(key, value); } catch (_) {}
  };
  const readDisplayMode = () => {
    const saved = readDisplayPreference(fullscreenDisplayKey);
    return displayOptions.some(([mode]) => mode === saved) ? saved : 'hidden';
  };

  let fullscreenMode = readDisplayMode();
  let guideSeen = readDisplayPreference(fullscreenGuideKey) === '1';
  let displaySettings = null;
  let fullscreenGuide = null;
  let fullscreenBadge = null;
  let displayHost = null;
  let fullscreenVideoKey = '';
  let guideTimer = 0;
  let badgeTimer = 0;
  let badgeFaded = false;
  let lastBudgetState = null;

  const clearFullscreenBadge = () => {
    clearTimeout(badgeTimer);
    fullscreenBadge?.remove();
    fullscreenBadge = null;
  };

  const dismissFullscreenGuide = () => {
    clearTimeout(guideTimer);
    fullscreenGuide?.remove();
    fullscreenGuide = null;
  };

  const markFullscreenGuideSeen = () => {
    guideSeen = true;
    saveDisplayPreference(fullscreenGuideKey, '1');
  };

  const refreshDisplayButtons = () => {
    for (const panel of [displaySettings, fullscreenGuide]) {
      panel?.querySelectorAll('[data-threef-fullscreen-display-mode]').forEach((button) => {
        const selected = button.dataset.threefFullscreenDisplayMode === fullscreenMode;
        button.setAttribute('aria-pressed', String(selected));
        button.style.background = selected ? '#284677' : '#22252c';
      });
    }
  };

  const makeDisplayButtons = () => {
    const group = document.createElement('div');
    group.setAttribute('role', 'group');
    group.setAttribute('aria-label', '전체화면 시청 안내 표시 방식');
    group.style.cssText = 'display:flex;flex-wrap:wrap;gap:6px;margin:6px 0 2px;';
    for (const [mode, label] of displayOptions) {
      const button = document.createElement('button');
      button.type = 'button';
      button.dataset.threefFullscreenDisplayMode = mode;
      button.textContent = label;
      button.style.cssText = 'color:#edf0f5;border:1px solid #626974;border-radius:5px;padding:5px 8px;font:inherit;cursor:pointer;';
      button.addEventListener('click', (event) => {
        event.stopPropagation();
        fullscreenMode = mode;
        saveDisplayPreference(fullscreenDisplayKey, mode);
        markFullscreenGuideSeen();
        dismissFullscreenGuide();
        clearFullscreenBadge();
        badgeFaded = false;
        syncDisplayPresentation();
      });
      group.append(button);
    }
    return group;
  };

  const syncDisplaySettings = () => {
    const target = document.querySelector('ytd-watch-flexy #below');
    if (!target) return;
    if (!displaySettings) {
      displaySettings = document.createElement('details');
      displaySettings.id = displaySettingsId;
      displaySettings.style.cssText = 'margin:8px 0;color:var(--yt-spec-text-secondary,#a9b0bd);font:12px/1.4 system-ui,sans-serif;';
      const summary = document.createElement('summary');
      summary.textContent = '3F 표시 설정';
      summary.style.cssText = 'width:max-content;cursor:pointer;';
      const label = document.createElement('span');
      label.textContent = '전체화면 시청 안내';
      displaySettings.append(summary, label, makeDisplayButtons());
    }
    if (displaySettings.parentElement !== target) {
      const metadata = target.querySelector('ytd-watch-metadata');
      if (metadata?.parentElement === target) metadata.after(displaySettings);
      else target.prepend(displaySettings);
    }
    refreshDisplayButtons();
  };

  const showFullscreenGuide = (host) => {
    fullscreenGuide = document.createElement('section');
    fullscreenGuide.id = fullscreenGuideId;
    fullscreenGuide.setAttribute('aria-label', '3F 전체화면 표시 설정');
    fullscreenGuide.style.cssText = 'position:fixed;top:20px;right:20px;z-index:2147483647;max-width:calc(100vw - 40px);width:286px;box-sizing:border-box;background:#181a1f;color:#edf0f5;border:1px solid #626974;border-radius:8px;padding:11px 13px;font:13px/1.45 system-ui,sans-serif;text-align:left;';
    const heading = document.createElement('strong');
    heading.textContent = '3F 전체화면 표시 설정';
    const body = document.createElement('div');
    body.textContent = '시청 안내 표시 방식을 선택하세요. 나중에 영상 아래 3F 표시 설정에서 바꿀 수 있어요.';
    fullscreenGuide.append(heading, body, makeDisplayButtons());
    host.append(fullscreenGuide);
    refreshDisplayButtons();
    markFullscreenGuideSeen();
    guideTimer = setTimeout(dismissFullscreenGuide, 8000);
  };

  const fullscreenStatusMessage = () => {
    if (isVideoExempt()) return '예외 영상 · 시청 허용 (미차감)';
    if (!lastBudgetState || hasBudgetLockFlag()) return '';
    const remaining = budgetRemaining(lastBudgetState);
    return Number.isFinite(remaining) ? 'FF 남은 시간 ' + format(remaining, true) : 'FF 시청 시간 제한 없음';
  };

  const syncDisplayPresentation = () => {
    const videoPage = /^\/(watch|shorts|live|embed)(?:\/|$)/.test(location.pathname);
    const fullscreen = videoPage ? document.fullscreenElement : null;
    const videoKey = fullscreen
      ? new URLSearchParams(location.search).get('v') || location.pathname
      : '';
    if (displayHost !== fullscreen || fullscreenVideoKey !== videoKey) {
      clearFullscreenBadge();
      dismissFullscreenGuide();
      badgeFaded = false;
      displayHost = fullscreen;
      fullscreenVideoKey = videoKey;
    }
    if (!fullscreen) {
      if (videoPage) syncDisplaySettings();
      else displaySettings?.remove();
      return;
    }
    displaySettings?.remove();
    // Chromium cannot render controls inside a fullscreen native video element.
    if (fullscreen.matches('video')) return;
    if (!guideSeen) showFullscreenGuide(fullscreen);
    const status = fullscreenMode === 'hidden' ? '' : fullscreenStatusMessage();
    if (!status) {
      clearFullscreenBadge();
      return;
    }
    if (badgeFaded) return;
    if (!fullscreenBadge) {
      fullscreenBadge = document.createElement('div');
      fullscreenBadge.id = 'threef-youtube-fullscreen-status';
      fullscreenBadge.style.cssText = 'position:fixed;top:18px;right:18px;z-index:2147483645;pointer-events:none;background:#181a1f;color:#edf0f5;border:1px solid #626974;border-radius:5px;padding:5px 8px;font:12px/1.35 system-ui,sans-serif;';
      if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
        fullscreenBadge.style.transition = 'opacity 220ms ease';
      }
      fullscreen.append(fullscreenBadge);
      if (fullscreenMode === 'fade') {
        badgeTimer = setTimeout(() => {
          badgeFaded = true;
          fullscreenBadge.style.opacity = '0';
          fullscreenBadge.setAttribute('aria-hidden', 'true');
          badgeTimer = setTimeout(clearFullscreenBadge, 230);
        }, 3000);
      }
    }
    if (fullscreenBadge.textContent !== status) fullscreenBadge.textContent = status;
  };

  const mount = () => {
    syncDisplayPresentation();
    mountGroupSettings();
    if (!location.pathname.startsWith('/watch') && !/^\/(shorts|live|embed)\//.test(location.pathname)) {
      root?.remove(); root = null; return;
    }
    syncSeeOnlyButton();
    if (document.fullscreenElement || isVideoExempt() || rewardGateLocked) { root?.remove(); root = null; return; }
    const target = document.querySelector('ytd-watch-flexy #secondary-inner')
      || document.querySelector('ytd-watch-flexy #below')
      || document.querySelector('ytd-reel-video-renderer')?.parentElement;
    if (!target) { root?.remove(); root = null; return; }
    if (!root || !root.isConnected) {
      root = document.createElement('section');
      root.id = 'threef-focusfense-youtube-budget';
      root.style.cssText = 'position:relative!important;inset:auto!important;z-index:1;display:block;box-sizing:border-box;width:100%;max-width:100%;max-height:none;overflow:visible;margin:0 0 12px;padding:10px 12px;border:1px solid #2C303A;border-radius:4px;background:#18181b;color:#EDF0F5;font:12px/1.4 system-ui,sans-serif;';
      const el = (tag, text, attrs = {}) => {
        const node = document.createElement(tag);
        if (text) node.textContent = text;
        for (const [key, value] of Object.entries(attrs)) node.setAttribute(key, value);
        return node;
      };
      const top = el('div'); top.style.cssText = 'display:flex;align-items:center;justify-content:space-between;gap:12px';
      const heading = el('strong', 'FocusFense 시청 시간'); heading.style.fontSize = '15px';
      const sync = el('span', '', { 'data-sync': '' }); sync.style.cssText = 'font-size:12px;color:#8B929E';
      top.append(heading, sync);
      const grid = el('div'); grid.style.cssText = 'display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-top:11px';
      const metric = (label, valueAttr, barAttr) => {
        const box = el('div');
        const cap = el('div', label); cap.style.cssText = 'font-size:11px;color:#8B929E';
        const val = el('div', '', { [valueAttr]: '' }); val.style.cssText = 'font-size:14px;font-weight:700;margin-top:2px';
        const track = el('div'); track.style.cssText = 'height:3px;background:#20232A;border-radius:2px;overflow:hidden;margin-top:5px';
        const bar = el('div', '', { [barAttr]: '' }); bar.style.cssText = 'height:100%;width:0;background:#4f8ef7;transition:width .2s';
        track.append(bar); box.append(cap, val, track); return box;
      };
      grid.append(metric('오늘 누적', 'data-daily', 'data-dailybar'), metric('최근 1시간', 'data-hourly', 'data-hourlybar'));
      const rem = el('div', '', { 'data-remaining': '' }); rem.style.cssText = 'font-size:21px;font-weight:700;margin-top:6px';
      const src = el('div', '', { 'data-source': '' }); src.style.cssText = 'font-size:11px;color:#8B929E;margin-top:2px';
      root.append(top, rem, src, grid);
    }
    if (root.parentElement !== target) target.prepend(root);
  };
  window.__3fRefreshYoutubeBudget = mount;

  window.__3fSetYoutubeBudget = (state) => {
    if (!state || typeof state !== 'object') return;
    lastBudgetState = state;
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
    enforcePlaybackBlock();
    mount(); if (!root) return;
    const dailyLimit = Number(state.dailyLimitMinutes || 0) * 60000;
    const hourLimit = Number(state.hourlyLimitMinutes || 0) * 60000;
    const daily = Math.max(0, Number(state.todayUsedMs || 0));
    const hour = Math.max(0, Number(state.hourUsedMs || 0));
    const remaining = budgetRemaining(state);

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
    pill.style.cssText = 'position:fixed!important;bottom:14px!important;right:16px!important;z-index:2147483647;display:none;align-items:center;gap:6px;padding:5px 10px;background:#181A1F;color:#4f8ef7;font:600 11px/1.2 system-ui,-apple-system,sans-serif;border-radius:4px;cursor:pointer;user-select:none;border:1px solid #2C303A;';
    const iconSpan = document.createElement('span');
    iconSpan.style.fontSize = '14px';
    iconSpan.textContent = '⏳';
    const textSpan = document.createElement('span');
    textSpan.id = 'threef-pending-text';
    textSpan.textContent = 'FF 예외 대기 중';
    pill.append(iconSpan, textSpan);
    pill.addEventListener('mouseenter', () => { pill.style.borderColor = '#4f8ef7'; pill.style.background = '#20232A'; });
    pill.addEventListener('mouseleave', () => { pill.style.borderColor = '#2C303A'; pill.style.background = '#181A1F'; });

    pillMenu = document.createElement('div');
    pillMenu.id = 'threef-focusfense-pending-menu';
    pillMenu.style.cssText = 'position:fixed!important;bottom:52px!important;right:16px!important;z-index:2147483647;display:none;width:300px;background:#181A1F;border:1px solid #2C303A;border-radius:4px;padding:12px;box-shadow:0 8px 24px rgba(0,0,0,0.45);color:#EDF0F5;font:12px system-ui,-apple-system,sans-serif;';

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

    if (document.fullscreenElement || scheduled.length === 0 && applied.length === 0) {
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
      pill.style.background = '#181A1F';
    } else {
      const txt = pill.querySelector('#threef-pending-text');
      if (txt) txt.textContent = `FF 예외 적용 완료 (${applied.length}건)`;
      pill.style.background = '#10b981';
    }

    while (pillMenu.firstChild) {
      pillMenu.removeChild(pillMenu.firstChild);
    }

    const header = document.createElement('div');
    header.style.cssText = 'display:flex;align-items:center;justify-content:space-between;border-bottom:1px solid #2C303A;padding-bottom:8px;margin-bottom:10px';
    const hStrong = document.createElement('strong');
    hStrong.style.cssText = 'font-size:13px;color:#EDF0F5';
    hStrong.textContent = 'FocusFence 예외 대기열';

    const rightHeaderGroup = document.createElement('div');
    rightHeaderGroup.style.cssText = 'display:flex;align-items:center;gap:6px;';

    const hBadge = document.createElement('span');
    hBadge.style.cssText = 'font-size:11px;color:#4f8ef7;background:#20232A;border:1px solid #2C303A;padding:2px 7px;border-radius:4px';
    hBadge.textContent = '10분 지연 우회 방지';

    const closeBtn = document.createElement('span');
    closeBtn.style.cssText = 'font-size:13px;color:#8B929E;cursor:pointer;padding:0 4px;line-height:1;font-weight:bold;';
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
    desc.style.cssText = 'font-size:11px;color:#8B929E;margin-bottom:10px;line-height:1.4';
    desc.textContent = "충동적 시청을 방지하기 위해 추가된 키워드는 10분 대기 후 적용되며, '이제 적용이 되었다!' 알림이 발송됩니다.";

    const listContainer = document.createElement('div');
    listContainer.style.cssText = 'max-height:180px;overflow-y:auto;display:flex;flex-direction:column;gap:6px';

    if (scheduled.length > 0) {
      const schedHeader = document.createElement('div');
      schedHeader.style.cssText = 'font-size:11px;font-weight:700;color:#8B929E;margin-top:4px';
      schedHeader.textContent = '대기 중인 키워드';
      listContainer.appendChild(schedHeader);

      for (const it of scheduled) {
        const remSec = Math.max(0, Math.floor(((it.applyAtMs || now) - now) / 1000));
        const m = Math.floor(remSec / 60);
        const s = remSec % 60;
        const row = document.createElement('div');
        row.style.cssText = 'display:flex;align-items:center;justify-content:space-between;background:#20232A;border:1px solid #2C303A;border-radius:4px;padding:6px 10px';
        const kwSpan = document.createElement('span');
        kwSpan.style.cssText = 'font-weight:700;color:#EDF0F5';
        const rawClean = String(it.keyword || '').replace(/^["']|["']$/g, '');
        kwSpan.textContent = `"${rawClean}"`;
        const timeSpan = document.createElement('span');
        timeSpan.style.cssText = 'font-size:11px;color:#4f8ef7;font-weight:600';
        timeSpan.textContent = `⏳ ${m}분 ${s}초 남음`;
        row.append(kwSpan, timeSpan);
        listContainer.appendChild(row);
      }
    }

    if (applied.length > 0) {
      const appHeader = document.createElement('div');
      appHeader.style.cssText = 'font-size:11px;font-weight:700;color:#8B929E;margin-top:6px';
      appHeader.textContent = '적용 완료된 키워드 (일정 시간 후 자동 소멸)';
      listContainer.appendChild(appHeader);

      for (const it of applied.slice(-3)) {
        const row = document.createElement('div');
        row.style.cssText = 'display:flex;align-items:center;justify-content:space-between;background:#20232A;border:1px solid #2C303A;border-radius:4px;padding:6px 10px';
        const kwSpan = document.createElement('span');
        kwSpan.style.cssText = 'font-weight:700;color:#EDF0F5';
        const rawClean = String(it.keyword || '').replace(/^["']|["']$/g, '');
        kwSpan.textContent = `"${rawClean}"`;
        const okSpan = document.createElement('span');
        okSpan.style.cssText = 'font-size:11px;color:#4f8ef7;font-weight:600';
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

  document.addEventListener('fullscreenchange', () => {
    if (document.fullscreenElement) {
      document.getElementById(scrollLockBannerId)?.remove();
    }
    syncSeeOnlyButton();
    if (lastBudgetState) window.__3fSetYoutubeBudget(lastBudgetState);
    else mount();
    if (pill) renderPendingMenu();
  }, true);
  document.addEventListener('yt-navigate-finish', mount, true);
  window.addEventListener('storage', (event) => {
    if (event.key === fullscreenGuideKey && event.newValue === '1') {
      guideSeen = true;
      dismissFullscreenGuide();
    }
    if (event.key !== fullscreenDisplayKey) return;
    fullscreenMode = readDisplayMode();
    clearFullscreenBadge();
    badgeFaded = false;
    syncDisplayPresentation();
  });

  setInterval(() => {
    if (pendingData.length > 0) {
      renderPendingMenu();
    }
    syncAppliedGroups();
    renderGroupStatus();
    neutralizeBudgetPause();
  }, 1000);

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', mountPill);
  } else {
    mountPill();
  }
})();
