// Storezen shared UI: searchable selects, sidebar toggle, AI markdown formatter, floating AI chat widget
document.addEventListener('DOMContentLoaded', function () {
    document.querySelectorAll('select.sz-searchable').forEach(function (el) {
        new TomSelect(el, {
            create: false,
            allowEmptyOption: true,
            maxOptions: 500,
            placeholder: el.getAttribute('data-placeholder') || 'Search...',
            onChange: function () {
                el.dispatchEvent(new Event('change', { bubbles: true }));
            }
        });
    });
});
(function () {
    const sidebar = document.getElementById('szSidebar');
    const toggleBtn = document.getElementById('sidebarToggleBtn');
    if (window.innerWidth >= 640 && localStorage.getItem('sz_sidebar_collapsed') === '1') {
        sidebar.classList.add('collapsed');
    }
    toggleBtn.addEventListener('click', function () {
        if (window.innerWidth < 640) {
            sidebar.classList.toggle('open');
        } else {
            sidebar.classList.toggle('collapsed');
            localStorage.setItem('sz_sidebar_collapsed', sidebar.classList.contains('collapsed') ? '1' : '0');
        }
    });

    // Shared safe Markdown formatter for AI replies (used by both /AiAssistant and floating bubble)
    window.szEscapeHtml = function (str) {
        return (str || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    };

    window.szFormatMarkdown = function (raw) {
        const escaped = window.szEscapeHtml(raw).replace(/\r\n/g, '\n');
        const lines = escaped.split('\n');
        let html = '';
        let inList = false;
        let listTag = 'ul';

        function formatInline(text) {
            return text
                .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
                .replace(/(^|[^*])\*([^*]+)\*(?!\*)/g, '$1<em>$2</em>')
                .replace(/`([^`]+)`/g, '<code>$1</code>');
        }

        function isTableRow(line) {
            return /^\s*\|.+\|\s*$/.test(line);
        }

        function isTableSeparator(line) {
            return /^\s*\|[\s:\-|]+\|\s*$/.test(line) && line.includes('-');
        }

        function parseCells(line) {
            return line.trim().replace(/^\|/, '').replace(/\|$/, '').split('|').map(c => c.trim());
        }

        function closeList() {
            if (inList) {
                html += `</${listTag}>`;
                inList = false;
            }
        }

        for (let i = 0; i < lines.length; i++) {
            const line = lines[i];

            // Markdown Table block: header row + separator row + body rows
            if (isTableRow(line) && i + 1 < lines.length && isTableSeparator(lines[i + 1])) {
                closeList();
                const headers = parseCells(line);
                html += '<div class="ai-table-wrap"><table class="ai-md-table"><thead><tr>';
                headers.forEach(h => { html += `<th>${formatInline(h)}</th>`; });
                html += '</tr></thead><tbody>';
                i += 2; // skip header & separator
                while (i < lines.length && isTableRow(lines[i])) {
                    const cells = parseCells(lines[i]);
                    html += '<tr>';
                    cells.forEach(c => { html += `<td>${formatInline(c)}</td>`; });
                    html += '</tr>';
                    i++;
                }
                html += '</tbody></table></div>';
                i--; // compensate for loop increment
                continue;
            }

            // Headings
            const headingMatch = line.match(/^\s*#{1,4}\s+(.+)$/);
            if (headingMatch) {
                closeList();
                html += `<div class="ai-md-heading">${formatInline(headingMatch[1])}</div>`;
                continue;
            }

            // Horizontal rule
            if (/^\s*[-*_]{3,}\s*$/.test(line)) {
                closeList();
                html += '<hr class="my-2" style="border-color: var(--sz-line);" />';
                continue;
            }

            // Unordered list
            if (/^\s*[-*•]\s+/.test(line)) {
                if (!inList || listTag !== 'ul') { closeList(); html += '<ul>'; inList = true; listTag = 'ul'; }
                html += '<li>' + formatInline(line.replace(/^\s*[-*•]\s+/, '')) + '</li>';
                continue;
            }

            // Ordered list
            if (/^\s*\d+\.\s+/.test(line)) {
                if (!inList || listTag !== 'ol') { closeList(); html += '<ol>'; inList = true; listTag = 'ol'; }
                html += '<li>' + formatInline(line.replace(/^\s*\d+\.\s+/, '')) + '</li>';
                continue;
            }

            closeList();
            if (line.trim().length > 0) {
                html += '<div class="mb-1">' + formatInline(line) + '</div>';
            }
        }

        closeList();
        return html;
    };

    // Floating AI Chat Bubble Controller (backed by MySQL ai_chat_sessions & ai_chat_messages)
    const fab = document.getElementById('szAiFab');
    const panel = document.getElementById('szAiPanel');
    if (!fab || !panel) return;
    const closeBtn = document.getElementById('szAiCloseBtn');
    const newBtn = document.getElementById('szAiNewBtn');
    const sessionSelect = document.getElementById('szAiSessionSelect');
    const messagesBox = document.getElementById('szAiMessages');
    const modelBadge = document.getElementById('szAiModelBadge');
    const form = document.getElementById('szAiForm');
    const input = document.getElementById('szAiInput');
    const sendBtn = document.getElementById('szAiSendBtn');

    let activeSessionId = null;
    let loadedOnce = false;

    function renderWidget(data) {
        activeSessionId = data.activeSessionId;
        modelBadge.textContent = (data.groqConfigured ? 'Groq Live · ' : 'Live MySQL · ') + data.model;

        sessionSelect.innerHTML = '';
        (data.sessions || []).forEach(s => {
            const opt = document.createElement('option');
            opt.value = s.id;
            opt.textContent = `${s.title} (${s.updatedAt})`;
            if (s.id === activeSessionId) opt.selected = true;
            sessionSelect.appendChild(opt);
        });

        messagesBox.innerHTML = '';
        if (!data.messages || data.messages.length === 0) {
            const wrap = document.createElement('div');
            wrap.className = 'd-flex flex-column gap-2 py-2';
            wrap.innerHTML = '<div class="small text-muted text-center mb-1">Quick questions for Storezen AI:</div>';
            ['What needs restocking?', 'Show revenue and payment summary', 'Which products have the highest margin?'].forEach(q => {
                const b = document.createElement('button');
                b.type = 'button';
                b.className = 'btn btn-outline-secondary btn-sm text-start';
                b.textContent = q;
                b.addEventListener('click', () => { input.value = q; form.dispatchEvent(new Event('submit')); });
                wrap.appendChild(b);
            });
            messagesBox.appendChild(wrap);
        } else {
            data.messages.forEach(m => {
                const div = document.createElement('div');
                div.className = 'sz-ai-msg ' + (m.sender === 'User' ? 'user' : 'assistant');
                div.innerHTML = m.sender === 'User'
                    ? window.szEscapeHtml(m.message).replace(/\n/g, '<br>')
                    : window.szFormatMarkdown(m.message);
                messagesBox.appendChild(div);
            });
        }
        messagesBox.scrollTop = messagesBox.scrollHeight;
    }

    async function loadState(sessionId) {
        const url = sessionId ? `/AiAssistant/WidgetState?sessionId=${sessionId}` : '/AiAssistant/WidgetState';
        const res = await fetch(url);
        if (res.ok) renderWidget(await res.json());
    }

    fab.addEventListener('click', async () => {
        panel.classList.toggle('open');
        if (panel.classList.contains('open') && !loadedOnce) {
            loadedOnce = true;
            await loadState();
        }
    });

    closeBtn.addEventListener('click', () => panel.classList.remove('open'));

    sessionSelect.addEventListener('change', async () => {
        await loadState(sessionSelect.value);
    });

    newBtn.addEventListener('click', async () => {
        const res = await fetch('/AiAssistant/WidgetNewSession', { method: 'POST' });
        if (res.ok) renderWidget(await res.json());
    });

    form.addEventListener('submit', async (e) => {
        e.preventDefault();
        const q = input.value.trim();
        if (!q || !activeSessionId) return;

        input.value = '';
        sendBtn.disabled = true;

        // Show user message optimistically
        const userDiv = document.createElement('div');
        userDiv.className = 'sz-ai-msg user';
        userDiv.textContent = q;
        messagesBox.appendChild(userDiv);

        const waitDiv = document.createElement('div');
        waitDiv.className = 'sz-ai-msg assistant text-muted';
        waitDiv.textContent = 'Thinking...';
        messagesBox.appendChild(waitDiv);
        messagesBox.scrollTop = messagesBox.scrollHeight;

        try {
            const res = await fetch('/AiAssistant/WidgetAsk', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ sessionId: activeSessionId, question: q })
            });
            if (res.ok) renderWidget(await res.json());
        } finally {
            sendBtn.disabled = false;
            input.focus();
        }
    });
})();
