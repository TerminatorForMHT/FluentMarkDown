/* Fluent Markdown · 原型交互脚本 */
(function () {
  'use strict';

  var root = document.documentElement;
  var app = document.getElementById('appWindow');
  var panes = document.getElementById('panes');
  var paneScroll = document.querySelector('.editor-pane .pane-scroll');
  var editorPane = document.querySelector('.editor-pane');
  var bubble = document.getElementById('bubble');
  var selEl = document.querySelector('.doc .sel');
  var aiPanel = document.getElementById('aiPanel');
  var aiBody = document.getElementById('aiBody');
  var toastEl = document.getElementById('toast');
  var toastTimer = null;

  /* 入场动画只播放一次：结束即移除，避免切换主题时被重放 */
  app.classList.add('enter');
  app.addEventListener('animationend', function () { app.classList.remove('enter'); }, { once: true });
  setTimeout(function () { app.classList.remove('enter'); }, 900);

  /* ---------- 主题 ---------- */
  function setTheme(theme) {
    root.setAttribute('data-theme', theme);
    document.querySelectorAll('[data-theme-set]').forEach(function (b) {
      b.classList.toggle('on', b.getAttribute('data-theme-set') === theme);
    });
  }
  document.querySelectorAll('[data-theme-set]').forEach(function (b) {
    b.addEventListener('click', function () { setTheme(b.getAttribute('data-theme-set')); });
  });
  document.querySelectorAll('[data-theme-toggle]').forEach(function (b) {
    b.addEventListener('click', function () {
      setTheme(root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark');
    });
  });

  /* ---------- 视图模式 ---------- */
  function setMode(mode) {
    panes.setAttribute('data-mode', mode);
    document.querySelectorAll('#modeGroup [data-mode]').forEach(function (b) {
      b.classList.toggle('on', b.getAttribute('data-mode') === mode);
    });
    editorPane.style.flex = '';
    document.querySelector('.preview-pane').style.flex = '';
    hideBubble(0);
  }
  document.querySelectorAll('#modeGroup [data-mode]').forEach(function (b) {
    b.addEventListener('click', function () { setMode(b.getAttribute('data-mode')); });
  });

  /* ---------- 侧栏分段 ---------- */
  var sbFiles = document.getElementById('sbFiles');
  var sbOutline = document.getElementById('sbOutline');
  document.querySelectorAll('#sbTabs [data-sb-view]').forEach(function (b) {
    b.addEventListener('click', function () {
      var view = b.getAttribute('data-sb-view');
      document.querySelectorAll('#sbTabs [data-sb-view]').forEach(function (x) { x.classList.toggle('on', x === b); });
      sbFiles.hidden = view !== 'files';
      sbOutline.hidden = view !== 'outline';
    });
  });

  /* ---------- 侧栏与专注模式 ---------- */
  document.querySelectorAll('[data-toggle-sidebar]').forEach(function (b) {
    b.addEventListener('click', function () { app.classList.toggle('sidebar-hidden'); });
  });
  document.querySelectorAll('[data-toggle-focus]').forEach(function (b) {
    b.addEventListener('click', function () { app.classList.toggle('focus-mode'); });
  });

  /* ---------- AI 面板 ---------- */
  var aiOpen = true;
  function setAi(open) {
    aiOpen = open;
    aiPanel.classList.toggle('hidden', !open);
    document.querySelectorAll('[data-toggle-ai]').forEach(function (b) { b.classList.toggle('on', open); });
  }
  document.querySelectorAll('[data-toggle-ai]').forEach(function (b) {
    b.addEventListener('click', function () { setAi(!aiOpen); });
  });
  document.querySelectorAll('[data-close-ai]').forEach(function (b) {
    b.addEventListener('click', function () { setAi(false); });
  });

  /* ---------- Toast ---------- */
  function toast(text) {
    toastEl.textContent = text || '已完成';
    toastEl.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { toastEl.classList.remove('show'); }, 1600);
  }
  document.querySelectorAll('[data-toast]').forEach(function (b) {
    b.addEventListener('click', function () { toast(b.getAttribute('data-toast')); });
  });
  document.querySelectorAll('[data-copy]').forEach(function (b) {
    b.addEventListener('click', function () {
      b.textContent = '已复制';
      toast('代码已复制到剪贴板');
      setTimeout(function () { b.textContent = '复制'; }, 1600);
    });
  });
  document.querySelectorAll('[data-apply]').forEach(function (b) {
    b.addEventListener('click', function () { toast('已替换原文 · Ctrl Z 可撤销'); });
  });

  /* ---------- 浮动工具条定位（悬停选中文字时出现） ---------- */
  var bubbleTimer = null;
  function positionBubble(show) {
    if (!bubble || !selEl) return;
    if (panes.getAttribute('data-mode') === 'preview') { bubble.classList.remove('show'); return; }
    var paneRect = editorPane.getBoundingClientRect();
    var selRect = selEl.getBoundingClientRect();
    if (!selRect.width) { bubble.classList.remove('show'); return; }
    var bw = bubble.offsetWidth || 250;
    var left = selRect.left - paneRect.left + selRect.width / 2;
    left = Math.max(bw / 2 + 12, Math.min(left, paneRect.width - bw / 2 - 12));
    var top = selRect.top - paneRect.top - 44;
    bubble.style.left = left + 'px';
    bubble.style.top = top + 'px';
    if (show !== false) bubble.classList.add('show');
  }
  function hideBubble(delay) {
    clearTimeout(bubbleTimer);
    bubbleTimer = setTimeout(function () { bubble.classList.remove('show'); }, delay || 220);
  }
  if (selEl) {
    selEl.addEventListener('mouseenter', function () { clearTimeout(bubbleTimer); positionBubble(true); });
    selEl.addEventListener('mouseleave', function () { hideBubble(260); });
  }
  if (bubble) {
    bubble.addEventListener('mouseenter', function () { clearTimeout(bubbleTimer); });
    bubble.addEventListener('mouseleave', function () { hideBubble(160); });
  }
  if (paneScroll) {
    paneScroll.addEventListener('scroll', function () { hideBubble(0); }, { passive: true });
  }
  window.addEventListener('resize', function () { if (bubble.classList.contains('show')) positionBubble(); });

  /* ---------- 分隔条拖动 ---------- */
  var splitter = document.getElementById('splitter');
  var previewPane = document.querySelector('.preview-pane');
  if (splitter && previewPane) {
    splitter.addEventListener('pointerdown', function (e) {
      e.preventDefault();
      splitter.classList.add('dragging');
      splitter.setPointerCapture(e.pointerId);
      var rowRect = panes.getBoundingClientRect();

      function move(ev) {
        var ratio = (ev.clientX - rowRect.left) / rowRect.width;
        ratio = Math.max(0.26, Math.min(0.74, ratio));
        editorPane.style.flex = '0 0 ' + (ratio * 100) + '%';
        previewPane.style.flex = '1 1 auto';
      }
      function up() {
        splitter.classList.remove('dragging');
        splitter.removeEventListener('pointermove', move);
        splitter.removeEventListener('pointerup', up);
        splitter.removeEventListener('pointercancel', up);
        hideBubble(0);
      }
      splitter.addEventListener('pointermove', move);
      splitter.addEventListener('pointerup', up);
      splitter.addEventListener('pointercancel', up);
    });
  }

  /* ---------- 命令面板 ---------- */
  var paletteLayer = document.getElementById('paletteLayer');
  var palInput = document.getElementById('palInput');
  var palList = document.getElementById('palList');

  function visibleItems() {
    return Array.prototype.filter.call(palList.querySelectorAll('.pal-item'), function (it) {
      return it.style.display !== 'none';
    });
  }
  function openPalette() {
    paletteLayer.classList.add('open');
    palInput.value = '';
    filterPalette('');
    setTimeout(function () { palInput.focus(); }, 60);
  }
  function closePalette() {
    paletteLayer.classList.remove('open');
    palInput.blur();
  }
  function filterPalette(q) {
    q = (q || '').trim().toLowerCase();
    palList.querySelectorAll('.pal-item').forEach(function (it) {
      it.style.display = !q || it.textContent.toLowerCase().indexOf(q) > -1 ? '' : 'none';
      it.classList.remove('sel');
    });
    palList.querySelectorAll('.pal-group').forEach(function (g) {
      var next = g.nextElementSibling;
      var any = false;
      while (next && !next.classList.contains('pal-group')) {
        if (next.classList.contains('pal-item') && next.style.display !== 'none') any = true;
        next = next.nextElementSibling;
      }
      g.style.display = any ? '' : 'none';
    });
    var first = visibleItems()[0];
    if (first) first.classList.add('sel');
  }
  document.querySelectorAll('[data-open-palette]').forEach(function (b) {
    b.addEventListener('click', openPalette);
  });
  paletteLayer.addEventListener('mousedown', function (e) {
    if (e.target === paletteLayer) closePalette();
  });
  palInput.addEventListener('input', function () { filterPalette(palInput.value); });
  palList.addEventListener('click', function (e) {
    var item = e.target.closest('.pal-item');
    if (!item) return;
    closePalette();
    toast('已执行：' + item.textContent.trim().replace(/\s+/g, ' ').slice(0, 18));
  });
  palList.addEventListener('mousemove', function (e) {
    var item = e.target.closest('.pal-item');
    if (!item) return;
    visibleItems().forEach(function (i) { i.classList.remove('sel'); });
    item.classList.add('sel');
  });

  document.addEventListener('keydown', function (e) {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      paletteLayer.classList.contains('open') ? closePalette() : openPalette();
      return;
    }
    if (!paletteLayer.classList.contains('open')) return;
    if (e.key === 'Escape') { closePalette(); return; }
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      var items = visibleItems();
      if (!items.length) return;
      var idx = items.findIndex(function (i) { return i.classList.contains('sel'); });
      idx = e.key === 'ArrowDown' ? (idx + 1) % items.length : (idx - 1 + items.length) % items.length;
      items.forEach(function (i) { i.classList.remove('sel'); });
      items[idx].classList.add('sel');
      items[idx].scrollIntoView({ block: 'nearest' });
      return;
    }
    if (e.key === 'Enter') {
      var sel = palList.querySelector('.pal-item.sel');
      if (sel) { e.preventDefault(); sel.click(); }
    }
  });

  /* ---------- AI 对话 ---------- */
  var replies = [
    '已按「短句 + 动词开头」重写，保留了原有的三点结构。要更克制可以再删掉连接词。',
    '补充了一段过渡，接在「编辑器内核」之后，长度约 80 字。需要我换成更技术化的口吻吗？',
    '可以。我把三条原则压缩成一句宣言：写作时，界面不存在。'
  ];
  var replyIdx = 0;

  function addUser(text) {
    var el = document.createElement('div');
    el.className = 'msg user';
    el.innerHTML = '<div class="bubble-msg"></div>';
    el.firstChild.textContent = text;
    aiBody.appendChild(el);
    aiBody.scrollTop = aiBody.scrollHeight;
  }
  function addReply() {
    var el = document.createElement('div');
    el.className = 'msg';
    el.innerHTML =
      '<div class="msg-avatar"><svg width="12" height="12" fill="currentColor"><use href="#i-sparkle"/></svg></div>' +
      '<div class="bubble-msg"><span class="typing"><i></i><i></i><i></i></span></div>';
    aiBody.appendChild(el);
    aiBody.scrollTop = aiBody.scrollHeight;
    setTimeout(function () {
      aiBody.removeChild(el);
      var done = document.createElement('div');
      done.className = 'msg';
      done.innerHTML =
        '<div class="msg-avatar"><svg width="12" height="12" fill="currentColor"><use href="#i-sparkle"/></svg></div>' +
        '<div class="bubble-msg"><p></p><div class="msg-actions">' +
        '<button data-act="replace">替换原文</button><button data-act="insert">插入</button><button data-act="retry">重试</button>' +
        '</div></div>';
      done.querySelector('p').textContent = replies[replyIdx % replies.length];
      replyIdx++;
      aiBody.appendChild(done);
      aiBody.scrollTop = aiBody.scrollHeight;
    }, 900);
  }
  document.querySelectorAll('[data-ask-ai]').forEach(function (b) {
    b.addEventListener('click', function () {
      var label = (b.textContent || '改写这段内容').trim();
      setAi(true);
      addUser(label);
      addReply();
    });
  });
  aiBody.addEventListener('click', function (e) {
    var btn = e.target.closest('[data-act]');
    if (!btn) return;
    toast(btn.getAttribute('data-act') === 'replace' ? '已替换原文' :
          btn.getAttribute('data-act') === 'insert' ? '已插入到光标处' : '正在重新生成');
  });
  var sendBtn = document.querySelector('[data-send]');
  var compose = document.querySelector('.compose-box textarea');
  function send() {
    var text = compose.value.trim();
    if (!text) { toast('请先输入内容'); return; }
    addUser(text);
    compose.value = '';
    addReply();
  }
  if (sendBtn) sendBtn.addEventListener('click', send);
  if (compose) {
    compose.addEventListener('keydown', function (e) {
      if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); send(); }
    });
  }

  /* ---------- 标签页 / 文件树 ---------- */
  document.querySelectorAll('.tab').forEach(function (tab) {
    tab.addEventListener('click', function (e) {
      if (e.target.closest('.tab-close')) {
        tab.remove();
        return;
      }
      document.querySelectorAll('.tab').forEach(function (t) { t.classList.remove('active'); });
      tab.classList.add('active');
    });
  });
  document.querySelectorAll('.tree-item').forEach(function (item) {
    item.addEventListener('click', function () {
      var parent = item.parentElement;
      parent.querySelectorAll('.tree-item').forEach(function (i) { i.classList.remove('active'); });
      item.classList.add('active');
    });
  });

  /* ---------- 侧栏折叠样式（补充） ---------- */
  var style = document.createElement('style');
  style.textContent =
    '.app-window.sidebar-hidden .sidebar{margin-left:-276px;opacity:0;pointer-events:none;}' +
    '@media (max-width:900px){.stage-hint{display:none}}';
  document.head.appendChild(style);

  /* ---------- 演示链接：prototype.html#dark / #selection / #palette ---------- */
  var hash = location.hash.replace('#', '');
  if (hash.indexOf('dark') > -1) setTheme('dark');
  if (hash.indexOf('selection') > -1) setTimeout(function () { positionBubble(true); }, 700);
  if (hash.indexOf('palette') > -1) setTimeout(openPalette, 500);
})();
