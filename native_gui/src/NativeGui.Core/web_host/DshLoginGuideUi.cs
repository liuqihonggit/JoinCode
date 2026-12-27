namespace JoinCode.Gui.WebHost;

/// <summary>
/// GUI 供应商/登录引导前端资产 — 以独立脚本注入 DSH index.html，不修改第三方前端构建产物。
/// <para>按人的操作顺序组织：选供应商 → 点官网注册并创建 API Key → 粘贴 Key 保存 →
/// 展示默认接入点与「供应商换端点时改哪个文件、哪个键」，并提供一键打开该配置文件。</para>
/// <para>自定义供应商（ADR 0254）：右侧表单填写名称/协议/接入点/模型/思考深度/API Key，
/// 支持「测试连接」与保存启用/删除；数据全部来自共享层（与 TUI /vendor 同一实现）。</para>
/// </summary>
internal static class DshLoginGuideUi {
    /// <summary>脚本注入标记（index.html 已注入时跳过，避免重复加载）。</summary>
    internal const string InjectionMarker = "loginGuide/ui.js";

    /// <summary>注入到 index.html 的 script 标签。</summary>
    internal const string ScriptTag = "<script src=\"/api/loginGuide/ui.js\"></script>";

    /// <summary>登录引导脚本正文（零依赖，用户数据一律 textContent 渲染，避免 HTML 注入）。</summary>
    internal const string Script = """
(function () {
  'use strict';
  if (window.__jccLoginGuide) { return; }
  window.__jccLoginGuide = true;

  var state = { view: null, selected: null, open: false, busy: false, message: '', adding: false, testText: '' };
  var toggle = null;
  var modal = null;
  var body = null;
  var status = null;

  function rpc(method, args) {
    var rpcId = 'login-' + Date.now() + '-' + Math.random().toString(16).slice(2);
    return fetch('/api/' + method, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ type: 'client-request', rpcId: rpcId, method: method, payload: { args: args || {} } }),
    }).then(function (response) { return response.json(); }).then(function (reply) {
      if (!reply || !reply.result) { throw new Error('宿主响应缺少 result'); }
      if (!reply.result.ok) {
        throw new Error((reply.result.error && reply.result.error.message) || '宿主拒绝了请求');
      }
      return reply.result.value;
    });
  }

  function el(tag, className, text) {
    var node = document.createElement(tag);
    if (className) { node.className = className; }
    if (text !== undefined && text !== null) { node.textContent = text; }
    return node;
  }

  function vendors() { return (state.view && state.view.vendors) ? state.view.vendors : []; }
  function selectedVendor() {
    var list = vendors();
    for (var i = 0; i < list.length; i++) {
      if (list[i].vendor === state.selected) { return list[i]; }
    }
    return list[0] || null;
  }

  function ensureUi() {
    if (toggle) { return; }
    var style = el('style');
    style.textContent = [
      '#jcc-login-toggle{position:fixed;right:16px;bottom:16px;z-index:2147483000;border:1px solid rgba(255,255,255,.18);',
      'border-radius:14px;background:#1f2430;color:#e8ecf5;font:13px/1.4 system-ui,sans-serif;padding:10px 14px;',
      'box-shadow:0 8px 24px rgba(0,0,0,.35);cursor:pointer}',
      '#jcc-login-toggle[hidden]{display:none}',
      '#jcc-login-mask{position:fixed;inset:0;z-index:2147483002;background:rgba(8,10,15,.65);display:flex;',
      'align-items:center;justify-content:center;padding:20px}',
      '#jcc-login-mask[hidden]{display:none}',
      '#jcc-login-modal{width:min(920px,100%);max-height:86vh;overflow:auto;border:1px solid rgba(255,255,255,.18);',
      'border-radius:16px;background:#171b24;color:#e8ecf5;font:13px/1.5 system-ui,sans-serif;box-shadow:0 20px 60px rgba(0,0,0,.5);padding:18px}',
      '.jcc-login-head{display:flex;align-items:center;gap:10px;margin-bottom:6px}',
      '.jcc-login-title{font-weight:600;font-size:16px;flex:1}',
      '.jcc-login-intro{color:#9aa4b2;margin-bottom:14px}',
      '.jcc-login-grid{display:grid;grid-template-columns:minmax(220px,1fr) minmax(300px,1.35fr);gap:14px}',
      '@media(max-width:720px){.jcc-login-grid{grid-template-columns:1fr}}',
      '.jcc-login-card{border:1px solid rgba(255,255,255,.12);border-radius:12px;padding:10px 12px;margin-bottom:8px;',
      'background:#1d222d;cursor:pointer}',
      '.jcc-login-card.selected{border-color:#4b9bff;background:#1e2a3c}',
      '.jcc-login-card-head{display:flex;align-items:center;gap:8px;font-weight:600}',
      '.jcc-login-badge{font-size:11px;font-weight:500;border-radius:999px;padding:2px 8px;background:#2b3342;color:#9aa4b2}',
      '.jcc-login-badge.ok{background:#1f5f46;color:#b8f0d4}',
      '.jcc-login-badge.active{background:#274b78;color:#cde4ff}',
      '.jcc-login-badge.custom{background:#4a3a1e;color:#ffd479}',
      '.jcc-login-sub{color:#9aa4b2;font-size:12px;margin-top:4px;word-break:break-all}',
      '.jcc-login-detail{border:1px solid rgba(255,255,255,.12);border-radius:12px;padding:14px;background:#1d222d}',
      '.jcc-login-detail h3{margin:0 0 8px;font-size:15px}',
      '.jcc-login-link{display:inline-block;color:#7cc0ff;text-decoration:underline;word-break:break-all;margin:4px 0}',
      '.jcc-login-section{border-top:1px solid rgba(255,255,255,.1);margin-top:12px;padding-top:10px}',
      '.jcc-login-label{color:#c8d0dc;font-weight:600;margin-bottom:4px}',
      '.jcc-login-mono{font:12px/1.5 ui-monospace,SFMono-Regular,Consolas,monospace;color:#9fb3c8;white-space:pre-wrap;word-break:break-all}',
      '.jcc-login-ok{color:#8fe3b0}', '.jcc-login-fail{color:#ff9a9a}',
      '.jcc-login-form{display:flex;gap:8px;margin-top:10px;flex-wrap:wrap}',
      '.jcc-login-input{flex:1;min-width:180px;border:1px solid rgba(255,255,255,.2);border-radius:8px;padding:8px 10px;',
      'background:#12161d;color:#e8ecf5;font:13px system-ui,sans-serif}',
      '.jcc-login-input:disabled{opacity:.7}',
      '.jcc-login-field{display:flex;flex-direction:column;gap:4px;margin-bottom:8px}',
      '.jcc-login-field span{color:#c8d0dc;font-size:12px;font-weight:600}',
      '.jcc-login-btn{border:1px solid rgba(255,255,255,.16);border-radius:8px;padding:7px 12px;background:#2a3140;',
      'color:#e8ecf5;cursor:pointer;font:12px system-ui,sans-serif}',
      '.jcc-login-btn.primary{background:#1f5f46;border-color:#2f8f68}',
      '.jcc-login-btn.danger{background:#5a2323;border-color:#8f3b3b}',
      '.jcc-login-btn:disabled{opacity:.5;cursor:not-allowed}',
      '.jcc-login-status{color:#9aa4b2;font-size:12px;min-height:18px;margin-top:10px}',
      '.jcc-login-warn{color:#ffd479;font-size:12px;margin-top:8px}',
      '.jcc-login-add{width:100%;margin-top:4px}',
    ].join('');
    document.head.appendChild(style);

    toggle = el('button', '', '供应商');
    toggle.id = 'jcc-login-toggle';
    toggle.type = 'button';
    toggle.addEventListener('click', function () { state.open = true; render(); });
    document.body.appendChild(toggle);

    modal = el('div');
    modal.id = 'jcc-login-mask';
    modal.addEventListener('click', function (event) {
      if (event.target === modal) { state.open = false; render(); }
    });
    var panel = el('div');
    panel.id = 'jcc-login-modal';
    var head = el('div', 'jcc-login-head');
    head.appendChild(el('div', 'jcc-login-title', 'AI 供应商与登录'));
    var close = el('button', 'jcc-login-btn', '关闭');
    close.type = 'button';
    close.addEventListener('click', function () { state.open = false; render(); });
    head.appendChild(close);
    panel.appendChild(head);
    panel.appendChild(el('div', 'jcc-login-intro',
      '预设供应商：点官网注册并创建 API Key → 粘贴保存；默认接入点已内置，换端点时按提示改配置或直接在「自定义供应商」里维护。'));
    body = el('div', 'jcc-login-grid');
    panel.appendChild(body);
    status = el('div', 'jcc-login-status');
    panel.appendChild(status);
    modal.appendChild(panel);
    document.body.appendChild(modal);
  }

  function refresh() {
    return rpc('loginGuide/catalog', {}).then(function (value) {
      state.view = value;
      if (!state.adding && !state.selected && vendors().length > 0) { state.selected = vendors()[0].vendor; }
      if (state.adding && !value.customVendorEnabled) { state.adding = false; }
      render();
    }).catch(function (error) {
      state.message = '供应商目录暂不可用：' + error.message;
      render();
    });
  }

  function render() {
    ensureUi();
    var view = state.view;
    var list = vendors();
    var configured = list.filter(function (v) { return v.configured; }).length;
    toggle.hidden = !view || !view.enabled || list.length === 0;
    toggle.textContent = '供应商 · ' + configured + '/' + list.length + ' 已配置';
    modal.hidden = !state.open || toggle.hidden;
    status.textContent = state.message || (view && view.notice) || '';
    if (modal.hidden) { return; }

    body.replaceChildren();
    var left = el('div');
    list.forEach(function (vendor) {
      var selected = !state.adding && vendor === selectedVendor();
      var card = el('div', 'jcc-login-card' + (selected ? ' selected' : ''));
      var cardHead = el('div', 'jcc-login-card-head');
      cardHead.appendChild(el('span', '', vendor.displayName));
      if (vendor.active) { cardHead.appendChild(el('span', 'jcc-login-badge active', '当前')); }
      if (vendor.isCustom) { cardHead.appendChild(el('span', 'jcc-login-badge custom', '自定义')); }
      cardHead.appendChild(el('span', 'jcc-login-badge' + (vendor.configured ? ' ok' : ''),
        vendor.configured ? '已配置' : '未配置'));
      card.appendChild(cardHead);
      card.appendChild(el('div', 'jcc-login-sub', vendor.vendor + ' · ' + vendor.protocol + (vendor.model ? ' · ' + vendor.model : '')));
      card.addEventListener('click', function () {
        state.adding = false;
        state.selected = vendor.vendor;
        state.message = '';
        state.testText = '';
        render();
      });
      left.appendChild(card);
    });
    if (view && view.customVendorEnabled) {
      var addBtn = el('button', 'jcc-login-btn jcc-login-add', '＋ 自定义供应商');
      addBtn.type = 'button';
      addBtn.disabled = state.busy;
      addBtn.addEventListener('click', function () {
        state.adding = true;
        state.message = '';
        state.testText = '';
        render();
      });
      left.appendChild(addBtn);
    }
    body.appendChild(left);
    body.appendChild(state.adding
      ? renderCustomForm(null)
      : renderDetail(selectedVendor()));
  }

  function renderDetail(vendor) {
    if (!vendor) {
      var empty = el('div', 'jcc-login-detail');
      empty.appendChild(el('div', 'jcc-login-sub', '暂无可用供应商；可点击左侧「＋ 自定义供应商」新增'));
      return empty;
    }
    if (vendor.isCustom) { return renderCustomForm(vendor); }
    var detail = el('div', 'jcc-login-detail');
    detail.appendChild(el('h3', '', vendor.displayName + '（' + vendor.vendor + '）'));

    detail.appendChild(el('div', 'jcc-login-label', '第 1 步 · 注册账号并创建 API Key'));
    if (vendor.signupUrl && state.view.openBrowser) {
      var link = el('a', 'jcc-login-link', vendor.signupUrl);
      link.href = vendor.signupUrl;
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
      detail.appendChild(link);
    } else if (vendor.signupUrl) {
      detail.appendChild(el('div', 'jcc-login-mono', vendor.signupUrl));
    } else {
      detail.appendChild(el('div', 'jcc-login-sub', '请访问供应商官方控制台注册并创建 API Key'));
    }

    var keySection = el('div', 'jcc-login-section');
    keySection.appendChild(el('div', 'jcc-login-label', '第 2 步 · 粘贴 API Key（仅保存在本机）'));
    var input = el('input', 'jcc-login-input');
    input.type = 'password';
    input.placeholder = '粘贴 ' + vendor.displayName + ' API Key';
    input.autocomplete = 'off';
    input.setAttribute('aria-label', vendor.displayName + ' API Key');
    var save = el('button', 'jcc-login-btn primary', '保存密钥');
    save.type = 'button';
    save.disabled = state.busy || !vendor.writable || vendor.credentialSource === 'env';
    save.addEventListener('click', function () { saveKey(vendor, input.value); });
    input.addEventListener('keydown', function (event) {
      if (event.key === 'Enter' && !save.disabled) { saveKey(vendor, input.value); }
    });
    var form = el('div', 'jcc-login-form');
    form.appendChild(input);
    form.appendChild(save);
    keySection.appendChild(form);
    if (vendor.credentialSource === 'env') {
      keySection.appendChild(el('div', 'jcc-login-warn',
        '当前密钥来自环境变量 ' + vendor.apiKeyRef + '（优先级高于本机保存值）；如需改用此处密钥，请先删除该环境变量。'));
    } else if (vendor.configured) {
      keySection.appendChild(el('div', 'jcc-login-sub',
        '已配置（来源：' + (vendor.credentialSource === 'stored' ? '本机登录存储' : vendor.credentialSource) + '），重新粘贴可替换。'));
    }
    detail.appendChild(keySection);

    var ep = el('div', 'jcc-login-section');
    ep.appendChild(el('div', 'jcc-login-label', '第 3 步 · 接入点（默认已内置，换端点时手动改）'));
    ep.appendChild(el('div', 'jcc-login-sub',
      '默认接入点：' + (vendor.defaultEndpoint || '无内置接入点（需自备）')
      + ' · 当前生效：' + (vendor.effectiveEndpoint || '未设置')));
    ep.appendChild(el('div', 'jcc-login-mono', vendor.endpointOverrideText));
    var openBtn = el('button', 'jcc-login-btn', '打开配置文件');
    openBtn.type = 'button';
    openBtn.disabled = state.busy;
    openBtn.addEventListener('click', openSettingsFile);
    ep.appendChild(openBtn);
    detail.appendChild(ep);
    return detail;
  }

  function field(labelText, name, value, placeholder, type, disabled) {
    var wrap = el('label', 'jcc-login-field');
    wrap.appendChild(el('span', '', labelText));
    var input = el('input', 'jcc-login-input');
    input.type = type || 'text';
    input.setAttribute('data-field', name);
    input.value = value || '';
    input.placeholder = placeholder || '';
    input.disabled = !!disabled;
    input.autocomplete = 'off';
    wrap.appendChild(input);
    return wrap;
  }

  function renderCustomForm(existing) {
    var detail = el('div', 'jcc-login-detail');
    detail.appendChild(el('h3', '', existing ? ('编辑自定义供应商 · ' + existing.vendor) : '新增自定义供应商'));
    detail.appendChild(el('div', 'jcc-login-sub',
      '字段全部为字符串，保存在 vendors.yml；API Key 加密保存在本机登录存储。供应商更换端点时，改这里的「接入点」即可。'));

    detail.appendChild(field('名称（小写字母开头，可含数字/下划线/连字符）', 'vendor',
      existing ? existing.vendor : '', 'my-deepseek', 'text', !!existing));
    detail.appendChild(field('显示名（可选）', 'displayName',
      existing ? existing.displayName : '', 'My DeepSeek'));
    detail.appendChild(field('协议', 'protocol',
      existing ? existing.protocol : '', 'openai-compatible（或 anthropic / azure / responses）'));
    detail.appendChild(field('接入点（endpoint）', 'endpoint',
      existing ? (existing.effectiveEndpoint || existing.defaultEndpoint || '') : '', 'https://api.example.com/v1'));
    detail.appendChild(field('模型名称', 'model',
      existing ? existing.model : '', 'deepseek-chat'));
    detail.appendChild(field('思考深度', 'effort',
      existing ? existing.effort : '', 'low / medium / high / max / auto（留空为 auto）'));
    detail.appendChild(field('API Key', 'apiKey', '',
      existing ? '留空沿用已保存密钥；粘贴新 Key 可替换' : '粘贴供应商控制台签发的 API Key', 'password'));

    if (existing) {
      var epInfo = el('div', 'jcc-login-section');
      epInfo.appendChild(el('div', 'jcc-login-label', '接入点与配置位置'));
      epInfo.appendChild(el('div', 'jcc-login-mono', existing.endpointOverrideText));
      detail.appendChild(epInfo);
    }

    var testOutput = el('div', 'jcc-login-mono' + (state.testText ? '' : ' jcc-login-ok'), state.testText || '');
    var buttons = [];
    var row = el('div', 'jcc-login-form');

    var testBtn = el('button', 'jcc-login-btn', '测试连接');
    testBtn.type = 'button';
    testBtn.disabled = state.busy || !(state.view && state.view.testConnectionEnabled);
    testBtn.title = (state.view && state.view.testConnectionEnabled) ? '' : '连接测试已关闭（JCC_CUSTOM_VENDOR_TEST=false）';
    buttons.push(testBtn);

    var saveBtn = el('button', 'jcc-login-btn primary', existing ? '保存修改并启用' : '保存并启用');
    saveBtn.type = 'button';
    saveBtn.disabled = state.busy;
    buttons.push(saveBtn);

    var deleteBtn = null;
    if (existing && existing.editable) {
      deleteBtn = el('button', 'jcc-login-btn danger', '删除');
      deleteBtn.type = 'button';
      deleteBtn.disabled = state.busy;
      buttons.push(deleteBtn);
    }
    function collect() {
      var result = {};
      var inputs = detail.querySelectorAll('[data-field]');
      for (var i = 0; i < inputs.length; i++) {
        result[inputs[i].getAttribute('data-field')] = inputs[i].value || '';
      }
      return result;
    }
    testBtn.addEventListener('click', function () {
      if (state.busy) { return; }
      if (!(state.view && state.view.testConnectionEnabled)) {
        testOutput.textContent = '连接测试已关闭（JCC_CUSTOM_VENDOR_TEST=false）';
        testOutput.className = 'jcc-login-mono jcc-login-warn';
        return;
      }
      state.busy = true;
      buttons.forEach(function (b) { b.disabled = true; });
      testOutput.className = 'jcc-login-mono';
      testOutput.textContent = '正在测试连接…';
      rpc('vendors/test', collect()).then(function (result) {
        testOutput.className = 'jcc-login-mono ' + (result.success ? 'jcc-login-ok' : 'jcc-login-fail');
        testOutput.textContent = (result.success ? '✓ ' : '✗ ') + result.message
          + (result.testUrl ? '\n请求地址: ' + result.testUrl + '（' + result.elapsedMs + ' ms）' : '');
      }).catch(function (error) {
        testOutput.className = 'jcc-login-mono jcc-login-fail';
        testOutput.textContent = '测试失败：' + error.message;
      }).then(function () {
        state.busy = false;
        buttons.forEach(function (b) {
          b.disabled = (b === testBtn) ? !(state.view && state.view.testConnectionEnabled) : false;
        });
      });
    });
    saveBtn.addEventListener('click', function () {
      if (state.busy) { return; }
      var payload = collect();
      if (!payload.vendor || !payload.vendor.trim()) {
        testOutput.className = 'jcc-login-mono jcc-login-fail';
        testOutput.textContent = '请先填写名称';
        return;
      }
      if (!payload.endpoint || !payload.endpoint.trim() || !payload.model || !payload.model.trim()) {
        testOutput.className = 'jcc-login-mono jcc-login-fail';
        testOutput.textContent = '接入点与模型名称必填';
        return;
      }
      state.busy = true;
      buttons.forEach(function (b) { b.disabled = true; });
      status.textContent = '正在保存…';
      var savedMessage = '';
      rpc('vendors/save', payload).then(function (message) {
        savedMessage = message;
        return rpc('vendors/activate', { vendor: payload.vendor.trim() }).then(function (activated) {
          state.message = savedMessage + '；' + activated;
        }).catch(function (error) {
          state.message = savedMessage + '（尚未激活：' + error.message + '）';
        });
      }).then(function () {
        state.busy = false;
        state.adding = false;
        state.selected = payload.vendor.trim().toLowerCase();
        state.testText = '';
        return refresh();
      }).catch(function (error) {
        state.busy = false;
        buttons.forEach(function (b) { b.disabled = false; });
        status.textContent = '保存失败：' + error.message;
      });
    });
    if (deleteBtn) {
      deleteBtn.addEventListener('click', function () {
        if (state.busy) { return; }
        state.busy = true;
        buttons.forEach(function (b) { b.disabled = true; });
        status.textContent = '正在删除…';
        rpc('vendors/remove', { vendor: existing.vendor }).then(function (message) {
          state.message = message;
          state.busy = false;
          state.adding = false;
          state.selected = null;
          state.testText = '';
          return refresh();
        }).catch(function (error) {
          state.busy = false;
          buttons.forEach(function (b) { b.disabled = false; });
          status.textContent = '删除失败：' + error.message;
        });
      });
    }

    row.appendChild(testBtn);
    row.appendChild(saveBtn);
    if (deleteBtn) { row.appendChild(deleteBtn); }
    detail.appendChild(row);
    if (!(state.view && state.view.testConnectionEnabled)) {
      detail.appendChild(el('div', 'jcc-login-warn', '连接测试已关闭（JCC_CUSTOM_VENDOR_TEST=false）：可保存配置，不发起探测。'));
    }
    detail.appendChild(testOutput);
    return detail;
  }

  function saveKey(vendor, value) {
    if (state.busy) { return; }
    if (!value || !value.trim()) { state.message = '请先粘贴 API Key'; render(); return; }
    state.busy = true;
    state.message = '正在保存…';
    render();
    rpc('credentials/set', { ref: vendor.apiKeyRef, value: value.trim() }).then(function () {
      state.message = vendor.displayName + ' 密钥已保存';
      return refresh();
    }).catch(function (error) {
      state.message = '保存失败：' + error.message;
    }).then(function () {
      state.busy = false;
      render();
    });
  }

  function openSettingsFile() {
    rpc('loginGuide/openEndpointConfig', {}).then(function (path) {
      state.message = path ? ('已尝试打开 ' + path) : '已打开配置文件';
    }).catch(function (error) {
      state.message = error.message;
    }).then(render);
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', refresh);
  } else {
    refresh();
  }
  document.addEventListener('visibilitychange', function () {
    if (!document.hidden) { refresh(); }
  });
})();
""";
}
