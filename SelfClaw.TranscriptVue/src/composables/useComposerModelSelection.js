import { computed, ref } from 'vue';
import { useHostBridge, isSuperseded } from './hostBridge.js';

const directModels = ref([]);
const activeDirectModelProfileId = ref('');
export function getSelectedModelProfileId() { return activeDirectModelProfileId.value || null; }

// 图片入口只看「当前选中模型是否多模态」：字段缺失或 null 一律按不支持处理，不抛错也不默认放开。
const selectedModelSupportsImages = computed(() => directModels.value
    .find((model) => model.modelProfileId === activeDirectModelProfileId.value)?.isMultimodal === true);
export function getSelectedModelSupportsImages() { return selectedModelSupportsImages.value; }

export function useComposerModelSelection(emit = () => {}) {
    const bridge = useHostBridge();
    const loaded = ref(false);
    const loadError = ref('');
    const pending = ref(false);
    let directGeneration = 0;
    const selectedDirectModel = computed(() => directModels.value.find((model) => model.modelProfileId === activeDirectModelProfileId.value));

    async function requestDirectModels() {
        const generation = ++directGeneration;
        try {
            const payload = await bridge.requestLatest('composer-direct-models', 'ai-providers/list-enabled-models');
            if (generation !== directGeneration) return;
            directModels.value = (payload.models || []).filter((model) => model.modelProfileId);
            activeDirectModelProfileId.value = directModels.value.some((model) => model.modelProfileId === payload.defaultModelProfileId)
                ? payload.defaultModelProfileId : '';
            loadError.value = '';
            loaded.value = true;
        } catch (failure) {
            if (generation === directGeneration && !isSuperseded(failure)) loadError.value = failure.message;
        }
    }

    async function pickDirectModel(model) {
        if (pending.value || !model?.modelProfileId) return;
        pending.value = true;
        directGeneration++;
        loadError.value = '';
        try {
            await bridge.request('ai-providers/set-default-model', { scope: 'desktop-default', modelProfileId: model.modelProfileId });
            activeDirectModelProfileId.value = model.modelProfileId;
            emit('update:model', model.modelProfileId);
        } catch (failure) { loadError.value = failure.message; }
        finally { pending.value = false; }
    }

    return {
        loaded,
        loadError,
        pending,
        selectedModelSupportsImages,
        directModels,
        activeDirectModelProfileId,
        selectedDirectModel,
        requestDirectModels,
        pickDirectModel,
    };
}
