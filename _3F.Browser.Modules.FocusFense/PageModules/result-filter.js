            (() => {
              const cfg = JSON.parse(__3F_FOCUSFENSE_CONFIG_JSON__);
              const marker = window.__3fFocusFenseResultFilter;
              const filterRevision = cfg.filterRevision || cfg.revision;
              if (marker?.revision === filterRevision && marker?.moduleSha256 === cfg.moduleSha256) { marker.rescan?.(); return; }
              marker?.dispose?.();
              const host = location.hostname.toLowerCase().replace(/\.$/, '');
              const youtube = host === 'youtube.com' || host.endsWith('.youtube.com');
              const ytCardSelector = 'ytd-video-renderer,ytd-compact-video-renderer,ytd-rich-item-renderer,ytd-grid-video-renderer,ytd-channel-renderer,ytd-playlist-renderer,ytd-radio-renderer,yt-lockup-view-model,ytd-ad-slot-renderer,ytd-promoted-sparkles-web-renderer,ytd-compact-promoted-item-renderer,ytd-promoted-video-renderer,ytd-in-feed-ad-layout-renderer';
              const hasStatisticsExemptTitleKeywords = Array.isArray(cfg.statisticsExemptTitleKeywords) && cfg.statisticsExemptTitleKeywords.length > 0;
              const google = /(^|\.)google\.(com|[a-z]{2,3}|(co|com)\.[a-z]{2})$/.test(host);
              const bing = host === 'bing.com' || host === 'strict.bing.com' || host.endsWith('.bing.com');
              const ddg = host === 'duckduckgo.com' || host === 'duck.com';
              const cardSelector = youtube ? (cfg.youtubeHome || cfg.youtubeResults || cfg.youtubeCardRules || cfg.hideYoutubeResultsWhenBudgetExceeded || hasStatisticsExemptTitleKeywords ? ytCardSelector : '') : google
                ? 'div.MjjYud,div.g,div[data-hveid],div[data-sokoban-container],article[data-testid="result"],div.isv-r,div.eA0Zlc,div[data-id][jsname]'
                : bing ? 'li.b_algo,li.b_img,div.b_imagePair' : ddg ? '[data-testid="result"],.results_links'
                : '';
              const observationRootSelector = youtube ? 'ytd-app,#content,#page-manager' : google
                ? '#search,#rso,main' : bing ? '#b_results,main' : ddg ? '#links,#react-root,main' : '';
              const normalize = value => String(value || '').normalize('NFKC').replace(/[\u200B-\u200D\uFEFF]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
              const visibleText = node => {
                let value = '';
                for (const element of [node, ...(node.querySelectorAll?.('[aria-label],[title],img[alt]') || [])]) {
                  value += ' ' + (element.getAttribute?.('aria-label') || '') + ' ' + (element.getAttribute?.('title') || '') + ' ' + (element.getAttribute?.('alt') || '');
                }
                const walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT);
                let current;
                while ((current = walker.nextNode())) {
                  const parent = current.parentElement;
                  if (!parent || parent.closest('script,style,noscript,template,[hidden],[aria-hidden="true"]')) continue;
                  value += ' ' + current.nodeValue;
                }
                return normalize(value);
              };
              const domains = (cfg.domains || []).map(x => String(x).toLowerCase().replace(/^\*\./, '').replace(/\.$/, '')).filter(Boolean);
              // Compile once per policy revision, not once per link/card/rule.
              // Exact domain/subdomain decisions use suffix Set lookups. Wildcard
              // families retain HostMatches' single-label semantics and are indexed
              // by literal final DNS label (or a fallback bucket for wildcard TLDs).
              const exactDomains = new Set(domains.filter(pattern => !pattern.includes('*')));
              const wildcardBuckets = new Map();
              for (const pattern of domains) {
                if (!pattern.includes('*')) continue;
                const escaped = pattern.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '[^.]*');
                const last = pattern.split('.').at(-1);
                const bucket = last.includes('*') ? '*' : last;
                if (!wildcardBuckets.has(bucket)) wildcardBuckets.set(bucket, []);
                wildcardBuckets.get(bucket).push(new RegExp('^' + escaped + '$', 'i'));
              }
              const domainCache = new Map();
              const hostBlocked = hostname => {
                const host = String(hostname).toLowerCase().replace(/^www\./, '').replace(/\.$/, '');
                if (domainCache.has(host)) return domainCache.get(host);
                const labels = host.split('.').filter(Boolean);
                const suffixes = labels.map((_, index) => labels.slice(index).join('.'));
                let blocked = suffixes.some(suffix => exactDomains.has(suffix));
                if (!blocked) {
                  for (const bucket of [labels.at(-1), '*']) {
                    for (const matcher of wildcardBuckets.get(bucket) || []) {
                      if (suffixes.some(suffix => matcher.test(suffix))) { blocked = true; break; }
                    }
                    if (blocked) break;
                  }
                }
                if (domainCache.size >= 2048) domainCache.delete(domainCache.keys().next().value);
                domainCache.set(host, blocked);
                return blocked;
              };
              const imageSourceSignaturePrefix = 'imgsrc:';
              const keywordValues = (cfg.keywords || []).map(normalize).filter(x => x.length >= 2 && !x.includes('*'));
              const imageSourceSignatures = keywordValues
                .filter(value => value.startsWith(imageSourceSignaturePrefix))
                .map(value => value.slice(imageSourceSignaturePrefix.length).trim())
                .filter(value => value.length >= 24);
              const keywords = keywordValues.filter(value => !value.startsWith(imageSourceSignaturePrefix));
              // Build one multi-pattern index per policy injection. Aho-Corasick
              // scans each normalized title/card once instead of calling
              // String.includes once for every configured keyword.
              const buildKeywordMatcher = values => {
                const nodes = [{ next: new Map(), failure: 0, output: false }];
                for (const value of values) {
                  let state = 0;
                  for (const character of value) {
                    let next = nodes[state].next.get(character);
                    if (next === undefined) {
                      next = nodes.length;
                      nodes[state].next.set(character, next);
                      nodes.push({ next: new Map(), failure: 0, output: false });
                    }
                    state = next;
                  }
                  nodes[state].output = true;
                }
                const queue = [...nodes[0].next.values()];
                for (let cursor = 0; cursor < queue.length; cursor++) {
                  const state = queue[cursor];
                  for (const [character, child] of nodes[state].next) {
                    let failure = nodes[state].failure;
                    while (failure && !nodes[failure].next.has(character)) failure = nodes[failure].failure;
                    nodes[child].failure = nodes[failure].next.get(character) ?? 0;
                    nodes[child].output ||= nodes[nodes[child].failure].output;
                    queue.push(child);
                  }
                }
                return text => {
                  if (nodes[0].output) return true;
                  let state = 0;
                  for (const character of String(text || '')) {
                    while (state && !nodes[state].next.has(character)) state = nodes[state].failure;
                    state = nodes[state].next.get(character) ?? 0;
                    if (nodes[state].output) return true;
                  }
                  return false;
                };
              };
              const keywordMatches = buildKeywordMatcher(keywords);
              let compactKeywordMatches = null;
              const compileWildcardRule = rawRule => {
                if (!rawRule || typeof rawRule !== 'object') return null;
                const pattern = normalize(rawRule.pattern).replace(/^\*+|\*+$/g, '');
                if (!pattern || pattern.replace(/\*/g, '').length < 2) return null;
                let regex = null;
                if (pattern.includes('*')) {
                  try {
                    const escaped = pattern.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
                    regex = new RegExp(escaped, 'i');
                  } catch (_) {
                    return null;
                  }
                }
                return {
                  pattern,
                  regex,
                  matchTitle: rawRule.matchTitle === true,
                  matchUrl: rawRule.matchUrl === true
                };
              };
              const wildcardRules = (Array.isArray(cfg.wildcardRules) ? cfg.wildcardRules : [])
                .map(compileWildcardRule)
                .filter(Boolean);
              const wildcardTitleRules = wildcardRules.filter(rule => rule.matchTitle);
              const wildcardUrlRules = wildcardRules.filter(rule => rule.matchUrl);
              const wildcardMatchesText = (text, rule) => {
                if (!text) return false;
                if (rule.regex) return rule.regex.test(text);
                return text.includes(rule.pattern);
              };
              const wildcardUrlHits = (raw, urlRules) => {
                if (!urlRules.length || !raw) return false;
                const pending = [String(raw || '')];
                const seen = new Set();
                for (let i = 0; i < pending.length && i < 8; i++) {
                  const candidate = pending[i];
                  if (!candidate || seen.has(candidate)) continue;
                  seen.add(candidate);
                  const normalizedCandidate = normalize(candidate);
                  if (urlRules.some(rule => wildcardMatchesText(normalizedCandidate, rule))) return true;
                  try {
                    const decoded = normalize(decodeURIComponent(candidate));
                    if (decoded && urlRules.some(rule => wildcardMatchesText(decoded, rule))) return true;
                  } catch (_) {}
                  try {
                    const u = new URL(candidate, location.href);
                    if (u.protocol !== 'http:' && u.protocol !== 'https:') continue;
                    const normalizedHref = normalize(u.href);
                    if (urlRules.some(rule => wildcardMatchesText(normalizedHref, rule))) return true;
                    if (google && /^\/(url|imgres)$/.test(u.pathname)) {
                      for (const k of ['url','q','imgurl','imgrefurl']) { const v = u.searchParams.get(k); if (v) pending.push(v); }
                    }
                  } catch (_) {}
                }
                return false;
              };
              const imageSourceHits = node => {
                if (!youtube || imageSourceSignatures.length === 0) return false;
                const images = node.querySelectorAll?.('img[src],img[srcset]') || [];
                for (const image of images) {
                  const candidates = [image.currentSrc, image.src, image.getAttribute?.('src'), image.getAttribute?.('srcset')];
                  for (const candidate of candidates) {
                    const source = normalize(candidate);
                    if (source && imageSourceSignatures.some(signature => source.includes(signature))) return true;
                  }
                }
                return false;
              };
              const videos = new Set((cfg.videoIds || []).map(x => String(x).toLowerCase()));
              const handles = new Set((cfg.handles || []).map(x => String(x).replace(/^@/, '').toLowerCase()));
              const channels = new Set((cfg.channelIds || []).map(x => String(x).toLowerCase()));
              const urlHits = raw => {
                const pending = [String(raw || '')];
                const seen = new Set();
                for (let i = 0; i < pending.length && i < 8; i++) {
                  try {
                    const u = new URL(pending[i], location.href);
                    if (u.protocol !== 'http:' && u.protocol !== 'https:') continue;
                    if (seen.has(u.href)) continue;
                    seen.add(u.href);
                    let h = u.hostname.toLowerCase().replace(/^www\./, '').replace(/\.$/, '');
                    if (hostBlocked(h)) return true;
                    if (google && /^\/(url|imgres)$/.test(u.pathname)) {
                      for (const k of ['url','q','imgurl','imgrefurl']) { const v = u.searchParams.get(k); if (v) pending.push(v); }
                    }
                  } catch (_) {}
                }
                return false;
              };
              const isGoogleImagesPage = () => {
                if (!google || location.pathname.toLowerCase() !== '/search') return false;
                try {
                  const params = new URL(location.href).searchParams;
                  return params.get('tbm') === 'isch' || params.get('udm') === '2';
                } catch (_) { return false; }
              };
              const blockedGoogleImagesQuery = () => {
                if (!isGoogleImagesPage()) return false;
                try {
                  const query = normalize(new URL(location.href).searchParams.get('q'));
                  if (query.length < 2) return false;
                  const compact = query.replace(/[\s\p{P}\p{S}]+/gu, '');
                  compactKeywordMatches ??= buildKeywordMatcher(
                    keywords.map(value => value.replace(/[\s\p{P}\p{S}]+/gu, '')));
                  if (keywordMatches(query) || compactKeywordMatches(compact)) return true;
                  return query.includes('주소') && /(?:link|링크|모음|모움|사이트)/i.test(query);
                } catch (_) { return false; }
              };
              const statsExemptTitleKeywords = [...new Set((cfg.statisticsExemptTitleKeywords || []).map(value => window.__3fYoutubeTitleKeywordMatcher?.normalize(value) || '').filter(x => x.length >= 2))];
              const pageAllowed = () => youtube
                ? (cfg.youtubeCardRules === true || (location.pathname.toLowerCase() === '/results' ? (cfg.youtubeResults || cfg.hideYoutubeResultsWhenBudgetExceeded || statsExemptTitleKeywords.length > 0) : (location.pathname === '/' || location.pathname === '') ? cfg.youtubeHome : false))
                : cfg.searchResults && (isGoogleImagesPage() || location.pathname.toLowerCase() === '/search' || (ddg && new URL(location.href).searchParams.has('q')));
              const highlightStyleId = 'threef-youtube-stat-exempt-style';
              let highlightStyle = document.getElementById(highlightStyleId);
              if (!highlightStyle && statsExemptTitleKeywords.length) {
                highlightStyle = document.createElement('style');
                highlightStyle.id = highlightStyleId;
                highlightStyle.textContent = '[data-3f-youtube-stat-exempt="1"]{color:#50f5a0!important;text-shadow:0 0 3px rgba(45,255,153,.95),0 0 9px rgba(45,255,153,.72),0 0 16px rgba(45,255,153,.42)!important}';
                (document.head || document.documentElement).appendChild(highlightStyle);
              }
              let budgetExceeded = false;
              const titleElements = node => {
                const selectors = 'a#video-title,a#video-title-link,.yt-lockup-metadata-view-model__title,h3';
                const result = [];
                if (node.matches?.(selectors)) result.push(node);
                node.querySelectorAll?.(selectors).forEach(title => result.push(title));
                return result;
              };
              const matchesExemptionKeyword = (title, keyword) => window.__3fYoutubeTitleKeywordMatcher?.matches(title, keyword) === true;
              const matchedStatisticsExemptionKeyword = node => {
                if (!youtube || !statsExemptTitleKeywords.length) return null;
                const title = normalize(titleElements(node).map(visibleText).join(' '));
                return statsExemptTitleKeywords.filter(keyword => matchesExemptionKeyword(title, keyword))
                  .sort((left, right) => right.length - left.length)[0] || null;
              };
              const wildcardTitleElements = node => {
                const selectors = 'a#video-title,a#video-title-link,.yt-lockup-metadata-view-model__title,h2,h3,[role="heading"]';
                const result = [];
                if (node.matches?.(selectors)) result.push(node);
                node.querySelectorAll?.(selectors).forEach(title => result.push(title));
                return result;
              };
              const hasStatisticsExemption = node => !!matchedStatisticsExemptionKeyword(node);
              const setStatisticsExemptionHighlight = (node, enabled) => {
                const keyword = enabled ? matchedStatisticsExemptionKeyword(node) : null;
                for (const title of titleElements(node)) {
                  if (keyword) {
                    title.setAttribute('data-3f-youtube-stat-exempt', '1');
                    title.setAttribute('data-3f-youtube-stat-exempt-keyword', keyword);
                  } else {
                    title.removeAttribute('data-3f-youtube-stat-exempt');
                    title.removeAttribute('data-3f-youtube-stat-exempt-keyword');
                  }
                }
              };
              const clearStatisticsExemptionHighlights = () => {
                document.querySelectorAll('[data-3f-youtube-stat-exempt="1"]').forEach(title => {
                  title.removeAttribute('data-3f-youtube-stat-exempt');
                  title.removeAttribute('data-3f-youtube-stat-exempt-keyword');
                });
              };
              let statisticsExemptionMenu = null;
              let statisticsExemptionTitle = null;
              const hideStatisticsExemptionMenu = () => {
                if (statisticsExemptionMenu) statisticsExemptionMenu.hidden = true;
                statisticsExemptionTitle = null;
              };
              const ensureStatisticsExemptionMenu = () => {
                if (statisticsExemptionMenu?.isConnected) return statisticsExemptionMenu;
                if (!document.body) return null;
                const menu = document.createElement('div');
                menu.setAttribute('role', 'menu');
                menu.setAttribute('aria-label', '3F 키워드 작업');
                menu.style.cssText = 'position:fixed;z-index:2147483647;min-width:190px;padding:4px;background:#20232a;border:1px solid #555b66;border-radius:6px;box-shadow:0 6px 24px rgba(0,0,0,.38);font:13px/1.4 system-ui,sans-serif;';
                menu.hidden = true;
                const removeButton = document.createElement('button');
                removeButton.type = 'button';
                removeButton.setAttribute('role', 'menuitem');
                removeButton.textContent = '현재 키워드 없애기';
                removeButton.style.cssText = 'display:block;width:100%;padding:8px 10px;border:0;border-radius:4px;background:transparent;color:#edf0f5;text-align:left;cursor:pointer;font:inherit;';
                removeButton.addEventListener('mouseenter', () => { removeButton.style.background = '#363b45'; });
                removeButton.addEventListener('mouseleave', () => { removeButton.style.background = 'transparent'; });
                removeButton.addEventListener('click', () => {
                  const target = statisticsExemptionTitle;
                  const keyword = target?.getAttribute('data-3f-youtube-stat-exempt-keyword');
                  const title = target?.textContent?.trim() || target?.getAttribute('title') || '';
                  const documentId = window.__3fYoutubeBudgetObserverState?.documentId || '';
                  hideStatisticsExemptionMenu();
                  if (!target?.isConnected || !keyword || !documentId) return;
                  try {
                    window.CefSharp.PostMessage(JSON.stringify({
                      type: '3f-youtube-exemption-keyword-remove-v1', documentId, keyword, title
                    }));
                  } catch (_) {}
                });
                menu.append(removeButton);
                document.body.append(menu);
                statisticsExemptionMenu = menu;
                return menu;
              };
              const onStatisticsExemptionContextMenu = event => {
                const target = event.target instanceof Element
                  ? event.target.closest('[data-3f-youtube-stat-exempt="1"]') : null;
                if (!target) { hideStatisticsExemptionMenu(); return; }
                const keyword = target.getAttribute('data-3f-youtube-stat-exempt-keyword');
                const menu = ensureStatisticsExemptionMenu();
                if (!keyword || !menu) return;
                event.preventDefault();
                event.stopPropagation();
                statisticsExemptionTitle = target;
                menu.hidden = false;
                menu.style.left = `${Math.max(4, Math.min(event.clientX, window.innerWidth - 210))}px`;
                menu.style.top = `${Math.max(4, Math.min(event.clientY, window.innerHeight - 48))}px`;
              };
              const onStatisticsExemptionPointerDown = event => {
                if (!statisticsExemptionMenu?.contains(event.target)) hideStatisticsExemptionMenu();
              };
              const onStatisticsExemptionKeyDown = event => {
                if (event.key === 'Escape') hideStatisticsExemptionMenu();
              };
              document.addEventListener('contextmenu', onStatisticsExemptionContextMenu, true);
              document.addEventListener('pointerdown', onStatisticsExemptionPointerDown, true);
              document.addEventListener('keydown', onStatisticsExemptionKeyDown, true);
              const matches = node => {
                if (blockedGoogleImagesQuery()) return true;
                if (wildcardTitleRules.length) {
                  const wcTitles = wildcardTitleElements(node);
                  const wcTitleText = wcTitles.length ? normalize(wcTitles.map(visibleText).join(' ')) : visibleText(node);
                  if (wcTitleText && wildcardTitleRules.some(rule => wildcardMatchesText(wcTitleText, rule))) return true;
                }
                // YouTube title/keyword rules are the common case. Check only
                // title nodes first so a match avoids walking every descendant
                // and every non-title label in the card.
                if (youtube && keywords.length) {
                  const titleText = normalize(titleElements(node).map(visibleText).join(' '));
                  if (titleText && keywordMatches(titleText)) return true;
                }
                // Avoid innerText: it can force a synchronous layout for every result card.
                const text = visibleText(node);
                if (keywordMatches(text)) return true;
                if (imageSourceHits(node)) return true;
                const links = node.querySelectorAll?.('a[href]') || [];
                let linkCount = 0;
                for (const a of links) {
                  if (++linkCount > 128) break;
                  const linkHref = a.href || a.getAttribute('href');
                  if (urlHits(linkHref)) return true;
                  if (wildcardUrlHits(linkHref, wildcardUrlRules)) return true;
                  if (!youtube) continue;
                  try {
                    const u = new URL(a.href, location.href);
                    const v = (u.searchParams.get('v') || '').toLowerCase();
                    if (v && videos.has(v)) return true;
                    const p = u.pathname.split('/').filter(Boolean);
                    if (p[0]?.startsWith('@') && handles.has(p[0].slice(1).toLowerCase())) return true;
                    if (p[0] === 'channel' && channels.has((p[1] || '').toLowerCase())) return true;
                  } catch (_) {}
                }
                return false;
              };
              const youtubeSearchMaskStyleId = 'threef-youtube-search-layout-mask';
              const setYoutubeSearchMaskStyle = () => {
                const active = youtube && location.pathname.toLowerCase() === '/results';
                let style = document.getElementById(youtubeSearchMaskStyleId);
                if (!active) { style?.remove(); return; }
                if (!style) {
                  style = document.createElement('style');
                  style.id = youtubeSearchMaskStyleId;
                  (document.head || document.documentElement).appendChild(style);
                }
                style.textContent = 'ytd-video-renderer[data-3f-focusfense-hidden="1"],ytd-rich-item-renderer[data-3f-focusfense-hidden="1"],ytd-grid-video-renderer[data-3f-focusfense-hidden="1"],yt-lockup-view-model[data-3f-focusfense-hidden="1"]{display:none!important;pointer-events:none!important}';
              };
              const restoreCard = node => {
                try {
                  const before=JSON.parse(node.getAttribute('data-3f-focusfense-before')||'[]');
                  if(before[0])node.style.setProperty('display',before[0],before[1]);else node.style.removeProperty('display');
                } catch (_) {}
                node.removeAttribute('data-3f-focusfense-hidden');
                node.removeAttribute('data-3f-focusfense-before');
              };
              const hideCard = node => {
                if (!node.hasAttribute('data-3f-focusfense-hidden'))
                  node.setAttribute('data-3f-focusfense-before',JSON.stringify([node.style.getPropertyValue('display'),node.style.getPropertyPriority('display')]));
                node.setAttribute('data-3f-focusfense-hidden','1');
                if (youtube && (location.pathname.toLowerCase() === '/results' || (() => { try { return localStorage.getItem('threef_youtube_see_only_allowed_v1') === '1'; } catch (_) { return false; } })())) {
                  try {
                    const before=JSON.parse(node.getAttribute('data-3f-focusfense-before')||'[]');
                    if(before[0])node.style.setProperty('display',before[0],before[1]);else node.style.removeProperty('display');
                  } catch (_) {}
                  return;
                }
                node.style.setProperty('display','none','important');
              };
              const googleImagesResultRoot = () => document.querySelector('#islmp') || document.querySelector('#islrg') ||
                document.querySelector('#search #rso') || document.querySelector('#rso') || document.querySelector('main');
              let scanned = 0, hidden = 0, scheduled = false, disposed = false, lastLocation = location.href;
              const scan = roots => { setYoutubeSearchMaskStyle();
                if (disposed) return;
                const scanStarted = performance.now();
                if (location.href !== lastLocation) { lastLocation = location.href; roots = null; }
                if (!pageAllowed()) {
                  for (const node of document.querySelectorAll('[data-3f-focusfense-hidden="1"]')) restoreCard(node);
                  clearStatisticsExemptionHighlights();
                  state.page='unfiltered';
                  state.queryBlocked=false;
                  if (!roots) rebindObserverRoots();
                  return;
                }
                const imagePage = isGoogleImagesPage();
                const queryBlocked = imagePage && blockedGoogleImagesQuery();
                const candidates = new Set();
                const add = root => {
                  if (!root || root.nodeType !== 1 || !cardSelector) return;
                  const own = root.matches?.(cardSelector) ? root : root.closest?.(cardSelector);
                  if (own) candidates.add(own);
                  root.querySelectorAll?.(cardSelector).forEach(n => candidates.add(n));
                };
                if (!roots) {
                  if (cardSelector) document.querySelectorAll(cardSelector).forEach(n => candidates.add(n));
                } else if (cardSelector) roots.forEach(add);
                for (const node of candidates) {
                  scanned++;
                  if (!node.isConnected) continue;
                  const statsExempt = hasStatisticsExemption(node);
                  setStatisticsExemptionHighlight(node, statsExempt);
                  const blockedByPolicy = matches(node);
                  let seeOnlyAllowed = false;
                  try { seeOnlyAllowed = localStorage.getItem('threef_youtube_see_only_allowed_v1') === '1'; } catch (_) {}
                  const hideForExhaustedBudget = youtube &&
                    (seeOnlyAllowed || (cfg.hideYoutubeResultsWhenBudgetExceeded === true && budgetExceeded)) &&
                    !statsExempt;
                  if (blockedByPolicy || hideForExhaustedBudget) {
                    hideCard(node); hidden++;
                  } else if (node.getAttribute('data-3f-focusfense-hidden') === '1') restoreCard(node);
                }
                const imageRoot = googleImagesResultRoot();
                if (imageRoot?.isConnected) {
                  if (imagePage && queryBlocked) hideCard(imageRoot);
                  else if (imageRoot.getAttribute('data-3f-focusfense-hidden') === '1') restoreCard(imageRoot);
                }
                const currentPage = youtube ? (location.pathname.toLowerCase() === '/results' ? 'youtube-results' : location.pathname === '/' ? 'youtube-home' : 'youtube') : imagePage ? 'google-images' : 'search';
                state.page=currentPage; state.queryBlocked=queryBlocked; state.scanned=scanned; state.hidden=hidden;
                state.scanCount++; state.lastScanMilliseconds=performance.now()-scanStarted; state.totalScanMilliseconds+=state.lastScanMilliseconds;
                if (!roots) rebindObserverRoots();
                // The host can request visibility before DOMContentLoaded starts the filter.
                if (google && document.readyState !== 'loading' &&
                    (queryBlocked || document.querySelector('#search,#rso,#islmp,#islrg'))) {
                  window.__3fGoogleSerpPrepaintRelease?.(true);
                }
              };
              const pending = new Set();
              const enqueueChangedNode = node => {
                const element = node?.nodeType === 1 ? node : node?.parentElement;
                if (element) pending.add(element);
              };
              const observer = new MutationObserver(records => {
                if (disposed) return;
                for (const r of records) {
                  if (r.type === 'childList') for (const n of r.addedNodes) enqueueChangedNode(n);
                  else enqueueChangedNode(r.target);
                }
                if (pending.size && !scheduled) { scheduled = true; requestAnimationFrame(() => { scheduled=false; if (disposed) { pending.clear(); return; } const batch=[...pending]; pending.clear(); scan(batch); }); }
              });
              let observingFallback = false;
              const rebindObserverRoots = () => {
                if (!observer || disposed) return;
                observer.disconnect();
                if (!cardSelector || !pageAllowed()) { observingFallback=false; state.observerRoots=0; return; }
                const roots = observationRootSelector ? document.querySelectorAll(observationRootSelector) : [];
                if (roots.length) {
                  observingFallback=false;
                  roots.forEach(root => observer.observe(root,{childList:true,subtree:true,characterData:true,attributes:true,attributeFilter:['aria-label','title','href','src','srcset']}));
                  state.observerRoots=roots.length;
                } else if (document.body) {
                  observingFallback=true;
                  observer.observe(document.body,{childList:true,subtree:true,characterData:true,attributes:true,attributeFilter:['aria-label','title','href','src','srcset']});
                  state.observerRoots=1;
                } else { observingFallback=false; state.observerRoots=0; }
              };
              const onPopState = () => scan(null);
              const onYoutubeNavigate = () => scan(null);
              const start = () => {
                if (disposed) return;
                scan(null);
              };
              const onReady = () => start();
              const state = {revision:filterRevision,moduleId:'3f.focusfense.result-filter',moduleVersion:cfg.moduleVersion,moduleSha256:cfg.moduleSha256,page:'starting',scanned:0,hidden:0,observerRoots:0,scanCount:0,lastScanMilliseconds:0,totalScanMilliseconds:0,rescan:()=>scan(null),setBudgetExceeded:value=>{budgetExceeded=value===true;scan(null);},dispose:()=>{
                if (disposed) return;
                disposed=true; observer.disconnect(); pending.clear();
                clearStatisticsExemptionHighlights();
                hideStatisticsExemptionMenu();
                statisticsExemptionMenu?.remove();
                statisticsExemptionMenu = null;
                document.removeEventListener('contextmenu', onStatisticsExemptionContextMenu, true);
                document.removeEventListener('pointerdown', onStatisticsExemptionPointerDown, true);
                document.removeEventListener('keydown', onStatisticsExemptionKeyDown, true);
                document.getElementById(highlightStyleId)?.remove();
                document.getElementById(youtubeSearchMaskStyleId)?.remove();
                window.removeEventListener('popstate',onPopState);
                document.removeEventListener('yt-navigate-finish',onYoutubeNavigate);
                document.removeEventListener('DOMContentLoaded',onReady);
              }
              };
              window.__3fFocusFenseResultFilter = state;
              window.__3fSetYoutubeBudgetVisibility = value => state.setBudgetExceeded(value);
              window.addEventListener('popstate',onPopState);
              document.addEventListener('yt-navigate-finish',onYoutubeNavigate);
              if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded',onReady,{once:true}); else start();
            })();
