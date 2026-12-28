namespace JoinCode.Gui.WebHost;

/// <summary>
/// GUI 通用配置中心前端资产（ADR 0262）— 以独立脚本注入 DSH index.html，不修改第三方前端构建产物。
/// <para>按人的操作顺序组织：看真实 settings.yml 路径与字段 → 逐项选择/输入/恢复默认 → 立即回读刷新；
/// 全部数据来自共享 <c>UserConfigCatalog</c>，与 TUI <c>/config guide</c> 同源。</para>
/// </summary>
internal static class DshConfigCenterUi {
    /// <summary>脚本注入标记（index.html 已注入时跳过，避免重复加载）。</summary>
    internal const string InjectionMarker = "config/ui.js";

    /// <summary>注入到 index.html 的 script 标签。</summary>
    internal const string ScriptTag = "<script src=\"/api/config/ui.js\"></script>";

    /// <summary>登录引导脚本正文（零依赖，用户数据一律 textContent 渲染，避免 HTML 注入）。</summary>
    internal const string Script = """
(function () {
  'use strict';
  if (window.__jccConfigCenter) { return; }
  window.__jccConfigCenter = true;

  var state = { view: null, open: false, busy: false, message: '' };
  var toggle = null, mask = null, body = null, status = null, pathNode = null, openBtn = null;

  function rpc(method, args) {
    var rpcId = 'cfg-' + Date.now() + '-' + Math.random().toString(16).slice(2);
    return fetch('/api/' + method, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ type: 'client-request', rpcId: rpcId, method: method, payload: { args: args || {} } })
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

  function ensureUi() {
    if (toggle) { return; }
    var style = el('style');
    style.textContent = [
      '#jcc-config-toggle{position:fixed;right:190px;bottom:16px;z-index:2147483000;border:1px solid rgba(255,255,255,.18);',
      'border-radius:14px;background:#1f2430;color:#e8ecf5;font:13px/1.4 system-ui,sans-serif;padding:10px 14px;',
      'box-shadow:0 8px 24px rgba(0,0,0,.35);cursor:pointer}',
      '#jcc-config-mask{position:fixed;inset:0;z-index:2147483002;background:rgba(8,10,15,.65);display:flex;',
      'align-items:center;justify-content:center;padding:20px}',
      '#jcc-config-mask[hidden]{display:none}',
      '#jcc-config-modal{width:min(860px,100%);max-height:86vh;overflow:auto;border:1px solid rgba(255,255,255,.18);',
      'border-radius:16px;background:#171b24;color:#e8ecf5;font:13px/1.5 system-ui,sans-serif;box-shadow:0 20px 60px rgba(0,0,0,.5);padding:18px}',
      '.jcc-cfg-head{display:flex;align-items:center;gap:8px;margin-bottom:6px}',
      '.jcc-cfg-title{font-weight:600;font-size:16px;flex:1}',
      '.jcc-cfg-intro{color:#9aa4b2;margin-bottom:10px}',
      '.jcc-cfg-path{font:12px/1.5 ui-monospace,SFMono-Regular,Consolas,monospace;color:#9fb3c8;',
      'white-space:pre-wrap;word-break:break-all;margin-bottom:12px}',
      '.jcc-cfg-row{border:1px solid rgba(255,255,255,.12);border-radius:10px;padding:10px 12px;margin-bottom:8px;background:#1d222d}',
      '.jcc-cfg-row-head{display:flex;align-items:center;gap:8px;flex-wrap:wrap}',
      '.jcc-cfg-key{font-weight:600}', '.jcc-cfg-badge{font-size:11px;border-radius:999px;padding:1px 7px;background:#2b3342;color:#9aa4b2}',
      '.jcc-cfg-desc{color:#9aa4b2;font-size:12px;margin-top:3px}',
      '.jcc-cfg-field{font:11px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;color:#9fb3c8;margin-top:3px}',
      '.jcc-cfg-controls{display:flex;gap:8px;flex-wrap:wrap;margin-top:8px}',
      '.jcc-cfg-input,.jcc-cfg-select{flex:1;min-width:180px;border:1px solid rgba(255,255,255,.2);border-radius:8px;',
      'padding:7px 10px;background:#12161d;color:#e8ecf5;font:13px system-ui,sans-serif}',
      '.jcc-cfg-btn{border:1px solid rgba(255,255,255,.16);border-radius:8px;padding:6px 11px;background:#2a3140;',
      'color:#e8ecf5;cursor:pointer;font:12px system-ui,sans-serif}',
      '.jcc-cfg-btn.primary{background:#1f5f46;border-color:#2f8f68}',
      '.jcc-cfg-btn:disabled{opacity:.5;cursor:not-allowed}',
      '.jcc-cfg-status{color:#9aa4b2;font-size:12px;min-height:18px;margin-top:10px}',
    ].join('');
    document.head.appendChild(style);

    toggle = el('button', '', '配置');
    toggle.id = 'jcc-config-toggle';
    toggle.type = 'button';
    toggle.addEventListener('click', function () { state.open = true; render(); refresh(); });
    document.body.appendChild(toggle);

    mask = el('div');
    mask.id = 'jcc-config-mask';
    mask.addEventListener('click', function (event) { if (event.target === mask) { state.open = false; render(); } });
    var panel = el('div');
    panel.id = 'jcc-config-modal';
    var head = el('div', 'jcc-cfg-head');
    head.appendChild(el('div', 'jcc-cfg-title', '常用配置（settings.yml）'));
    var refreshBtn = el('button', 'jcc-cfg-btn', '刷新');
    refreshBtn.type = 'button';
    refreshBtn.addEventListener('click', refresh);
    head.appendChild(refreshBtn);
    openBtn = el('button', 'jcc-cfg-btn', '打开配置文件');
    openBtn.type = 'button';
    openBtn.addEventListener('click', function () {
      rpc('config/openDocument', {}).then(function (msg) { state.message = msg; renderStatus(); refresh(); })
        .catch(function (err) { state.message = err.message; renderStatus(); });
    });
    head.appendChild(openBtn);
    var close = el('button', 'jcc-cfg-btn', '关闭');
    close.type = 'button';
    close.addEventListener('click', function () { state.open = false; render(); });
    head.appendChild(close);
    panel.appendChild(head);
    panel.appendChild(el('div', 'jcc-cfg-intro',
      '此处逐项编辑用户主配置，与 TUI /config guide 共用同一套校验与落盘；也可以直接用编辑器修改 settings.yml。'));
    pathNode = el('div', 'jcc-cfg-path');
    panel.appendChild(pathNode);
    body = el('div');
    panel.appendChild(body);
    status = el('div', 'jcc-cfg-status');
    panel.appendChild(status);
    mask.appendChild(panel);
    document.body.appendChild(mask);
  }

  function render() {
    ensureUi();
    mask.hidden = !state.open;
    var view = state.view;
    openBtn.hidden = !(view && view.openDocumentEnabled);
    pathNode.textContent = view ? ('配置文件: ' + view.filePath + '（字段路径与 /config where 一致）') : '';
    body.textContent = '';
    var entries = view && view.entries ? view.entries : [];
    entries.forEach(renderRow);
    renderStatus();
  }

  function renderStatus() {
    if (status) { status.textContent = state.message || ''; }
  }

  function renderRow(entry) {
    var row = el('div', 'jcc-cfg-row');
    var head = el('div', 'jcc-cfg-row-head');
    head.appendChild(el('span', 'jcc-cfg-key', entry.key));
    head.appendChild(el('span', 'jcc-cfg-badge', entry.type));
    row.appendChild(head);
    row.appendChild(el('div', 'jcc-cfg-desc', entry.description || ''));
    row.appendChild(el('div', 'jcc-cfg-field', '字段: ' + entry.fieldPath + '  |  当前: ' + (entry.currentValue === null ? '(未设置)' : entry.currentValue)));

    var options = entry.options || [];
    var control;
    if (options.length > 0 || entry.type === 'boolean') {
      control = el('select', 'jcc-cfg-select');
      var unset = el('option', '', '(未设置)');
      unset.value = '';
      control.appendChild(unset);
      var values = options.length > 0 ? options : ['true', 'false'];
      values.forEach(function (value) {
        var option = el('option', '', value);
        option.value = value;
        control.appendChild(option);
      });
      control.value = entry.currentValue === null ? '' : String(entry.currentValue);
    } else {
      control = el('input', 'jcc-cfg-input');
      control.type = 'text';
      control.value = entry.currentValue === null ? '' : String(entry.currentValue);
      control.placeholder = '输入新值';
    }

    var controls = el('div', 'jcc-cfg-controls');
    controls.appendChild(control);
    var save = el('button', 'jcc-cfg-btn primary', '保存');
    save.type = 'button';
    save.addEventListener('click', function () {
      state.busy = true;
      state.message = '正在保存 ' + entry.key + ' ...';
      renderStatus();
      rpc('config/set', { key: entry.key, value: control.value }).then(function (msg) {
        state.message = msg;
        return refresh();
      }).catch(function (err) { state.message = err.message; })
        .finally(function () { state.busy = false; render(); });
    });
    controls.appendChild(save);
    var reset = el('button', 'jcc-cfg-btn', '恢复默认');
    reset.type = 'button';
    reset.addEventListener('click', function () {
      state.busy = true;
      state.message = '正在恢复 ' + entry.key + ' ...';
      renderStatus();
      rpc('config/remove', { key: entry.key }).then(function (msg) {
        state.message = msg;
        return refresh();
      }).catch(function (err) { state.message = err.message; })
        .finally(function () { state.busy = false; render(); });
    });
    controls.appendChild(reset);
    row.appendChild(controls);
    body.appendChild(row);
  }

  function refresh() {
    return rpc('config/catalog', {}).then(function (view) {
      state.view = view;
      render();
    }).catch(function (err) {
      state.message = err.message;
      state.view = null;
      render();
    });
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', refresh);
  } else {
    refresh();
  }
})();
""";
}
