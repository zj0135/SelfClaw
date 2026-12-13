import { test, expect } from '@playwright/test';
import { installActivityHost } from '../fixtures/activityHost.js';
import { installQueueHost } from '../fixtures/queueHost.js';

const SECOND_CONVERSATION = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';

test.beforeEach(async ({ page }) => {
    await page.addInitScript({ content: '(' + installActivityHost.toString() + ')();(' + installQueueHost.toString() + ')();' });
    await page.goto('/');
    await page.evaluate(() => window.queueFixture.transcript());
});

async function queuedItemIds(page) {
    return page.evaluate(() => (JSON.parse(localStorage.getItem('queue-items'))[window.activityFixture.parent] || []).map(item => item.inputId));
}

test('queues while busy, preserves the draft until ACK, and keeps list after pause/resume results', async ({ page }) => {
    await page.evaluate(() => window.queueFixture.holdAck(true));
    const editor = page.locator('.composer-editor');
    await editor.fill('Queued B');
    await editor.press('Enter');
    await expect(page.locator('.queue-preview')).toHaveText('Queued B');
    await expect(editor).toHaveText('Queued B');
    await page.evaluate(() => window.queueFixture.releaseAck());
    await expect(editor).toHaveText('');
    await page.getByRole('button', { name: '暂停队列', exact: true }).click();
    await expect(page.getByRole('button', { name: '恢复队列', exact: true })).toBeVisible();
    await expect(page.locator('.queue-preview')).toHaveText('Queued B');
    await page.getByRole('button', { name: '恢复队列', exact: true }).click();
    await expect(page.getByRole('button', { name: '暂停队列', exact: true })).toBeVisible();
    await expect(page.locator('.queue-preview')).toHaveText('Queued B');
    await page.locator('.conversation-queue').getByRole('button', { name: '取消', exact: true }).click();
    await expect(page.locator('.queue-preview')).toHaveCount(0);
});

test('reload restores the accepted queue through a new GUID subscription', async ({ page }) => {
    const editor = page.locator('.composer-editor');
    await editor.fill('Survives reload');
    await editor.press('Enter');
    await expect(page.locator('.queue-preview')).toHaveText('Survives reload');
    await page.reload();
    await page.evaluate(() => window.queueFixture.transcript());
    await expect(page.locator('.queue-preview')).toHaveText('Survives reload');
    await expect(page.locator('.queue-item[data-status="pending"]')).toHaveCount(1);
});

test('drops a consumed steer from the queue card instead of leaving a notice', async ({ page }) => {
    const editor = page.locator('.composer-editor');
    await editor.fill('focus on tests');
    await editor.press('Enter');
    const promote = page.locator('.queue-item [aria-label="调整当前任务"]');
    await expect(promote).toBeDisabled();

    await page.evaluate(() => window.queueFixture.setSteerable('turn-42'));
    await expect(promote).toBeEnabled();
    await promote.click();

    await expect(page.locator('.queue-item[data-kind="steer"]')).toContainText('等待生效');

    // The boundary consumes the steer: the whole card must go, with nothing left behind.
    const [inputId] = await queuedItemIds(page);
    await page.evaluate(id => window.queueFixture.consumeSteer(id), inputId);
    await expect(page.locator('.conversation-queue')).toHaveCount(0);
    await expect(page.locator('.queue-notice')).toHaveCount(0);
});

test('keeps the approval bar independent from steering and drops it after supersede', async ({ page }) => {
    await page.evaluate(() => window.activityFixture.send({ type: 'tool-approval/state', revision: 1,
        approval: { toolExecutionId: 'tool-1', displayName: 'Write file', conversationId: window.activityFixture.parent } }));
    await expect(page.locator('.tool-approval-bar')).toBeVisible();

    await page.evaluate(() => window.queueFixture.setSteerable('turn-3'));
    const editor = page.locator('.composer-editor');
    await editor.fill('skip that write');
    await editor.press('Enter');
    await page.locator('.queue-item [aria-label="调整当前任务"]').click();
    await expect(page.locator('.queue-item[data-kind="steer"]')).toHaveCount(1);
    await expect(page.locator('.tool-approval-bar')).toBeVisible();

    // The host supersedes the pending approval when the steer claim lands: the old allow button must go away.
    await page.evaluate(() => window.activityFixture.send({ type: 'tool-approval/state', revision: 2, approval: null }));
    await expect(page.locator('.tool-approval-bar')).toHaveCount(0);
});

test('promotes a pending follow-up without duplicating the input', async ({ page }) => {
    await page.evaluate(() => window.queueFixture.setSteerable('turn-9'));
    const editor = page.locator('.composer-editor');
    await editor.fill('reuse my identity');
    await editor.press('Enter');
    const [inputId] = await queuedItemIds(page);

    await page.locator('.queue-item [aria-label="调整当前任务"]').click();

    await expect(page.locator('.queue-item[data-kind="steer"]')).toHaveCount(1);
    await expect(page.locator('.queue-item')).toHaveCount(1);
    expect(await queuedItemIds(page)).toEqual([inputId]);
});

test('keeps the edited body on a conflict and saves again with the refreshed revision', async ({ page }) => {
    const editor = page.locator('.composer-editor');
    await editor.fill('first draft');
    await editor.press('Enter');
    await expect(page.locator('.queue-preview')).toHaveText('first draft');

    await page.locator('.queue-item [aria-label="编辑"]').click();
    const queueEditor = page.locator('textarea[aria-label="编辑待发送内容"]');
    await queueEditor.fill('conflicting edit');
    await page.evaluate(() => window.queueFixture.conflictNextEdit());
    await page.locator('[aria-label="保存编辑"]').click();

    await expect(page.locator('.queue-error')).toContainText('队列已变化');
    await expect(queueEditor).toHaveValue('conflicting edit');

    await page.locator('[aria-label="保存编辑"]').click();
    await expect(queueEditor).toHaveCount(0);
    await expect(page.locator('.queue-preview')).toHaveText('conflicting edit');
    await expect(page.locator('.queue-item')).toHaveCount(1);
});

test('an old conversation ACK cannot clear the new conversation draft', async ({ page }) => {
    await page.evaluate(() => window.queueFixture.holdAck(true));
    const editor = page.locator('.composer-editor');
    await editor.fill('for conversation A');
    await editor.press('Enter');
    await expect(page.locator('.queue-preview')).toHaveText('for conversation A');

    await page.evaluate(id => window.queueFixture.transcript({ conversationId: id, message: 'Conversation B transcript' }), SECOND_CONVERSATION);
    await expect(page.locator('.queue-preview')).toHaveCount(0);
    await page.evaluate(() => window.queueFixture.releaseAck());
    await expect(editor).toHaveText('for conversation A');
    await expect(page.locator('.composer-error')).toHaveCount(0);
});

test('held items stay blocking after resume and retry reuses the same input', async ({ page }) => {
    await page.evaluate(() => window.queueFixture.setSteerable('turn-1'));
    const editor = page.locator('.composer-editor');
    await editor.fill('will be held');
    await editor.press('Enter');
    await page.evaluate(() => {
        const store = JSON.parse(localStorage.getItem('queue-items'));
        const item = store[window.activityFixture.parent][0];
        item.status = 'held';
        item.reasonCode = 'model-disabled';
        localStorage.setItem('queue-items', JSON.stringify(store));
    });
    await page.reload();
    await page.evaluate(() => window.queueFixture.transcript());

    const row = page.locator('.queue-item[data-status="held"]');
    await expect(row).toContainText('所选模型不可用');
    await expect(row).toContainText('待处理');
    const [inputId] = await queuedItemIds(page);
    await row.getByRole('button', { name: '重试', exact: true }).click();
    await expect(page.locator('.queue-item[data-status="pending"]')).toHaveCount(1);
    expect(await queuedItemIds(page)).toEqual([inputId]);
});

test('a busy non-Direct turn never offers queue or adjustment actions', async ({ page }) => {
    await page.evaluate(() => window.queueFixture.transcript({ agentMode: 'external' }));
    await expect(page.getByRole('button', { name: '停止生成', exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: '调整当前任务', exact: true })).toHaveCount(0);
    await expect(page.getByRole('button', { name: '加入队列', exact: true })).toHaveCount(0);
    await expect(page.locator('.conversation-queue')).toHaveCount(0);
});

test('编辑器保持 textarea 的观感：聚焦无边框、输入区与原来同高', async ({ page }) => {
    // ComposerInput 是多根节点组件，父组件的 scoped 样式到不了编辑器根节点：
    // 外观必须由 ComposerEditor 自己持有，否则会退回浏览器默认的 contenteditable 焦点框。
    const editor = page.locator('.composer-editor');
    await editor.click();
    const metrics = await editor.evaluate((element) => {
        const style = getComputedStyle(element);
        return {
            outlineStyle: style.outlineStyle,
            borderTopWidth: style.borderTopWidth,
            minHeight: style.minHeight,
            height: element.getBoundingClientRect().height,
        };
    });
    expect(metrics.outlineStyle).toBe('none');
    expect(metrics.borderTopWidth).toBe('0px');
    expect(metrics.minHeight).toBe('64px');
    expect(metrics.height).toBeGreaterThanOrEqual(64);
});
