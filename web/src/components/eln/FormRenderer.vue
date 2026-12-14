<script setup>
import { computed, reactive } from 'vue'
import FormFieldControl from './FormFieldControl.vue'

/**
 * 表单渲染器：按模板 schema 渲染可编辑表单。
 *
 * 单向数据流：任何修改都通过 `update:modelValue` 抛出**整份新对象**，
 * 不在组件内改 props。表单数据天然是"整体保存"的语义，这样父组件
 * （记录页）只需要持有一份 data，保存/解析填入都简单直接。
 *
 * 「记录是模板的副本」这一条在这里落地：
 *  - 混排块的文字属于模板，但记录里可改；改过的文字存 data.__content[字段key]，
 *    没改过就用模板原文。控件、校验、计算全部照旧。
 *  - 分区末尾允许追加自由说明段落，存 data.__extra[分区key]。
 * 这两类键服务端校验会忽略，不影响必填与计算。
 */
const props = defineProps({
  schema: { type: Object, required: true },
  modelValue: { type: Object, default: () => ({}) },
  disabled: { type: Boolean, default: false },
  /** 当前记录的检项编码：仪器下拉据此过滤台账 */
  check: { type: String, default: '' },
})

const emit = defineEmits(['update:modelValue'])

const sections = computed(() => props.schema?.sections ?? [])

const contentOverrides = computed(() => props.modelValue?.__content ?? {})
const extraTexts = computed(() => props.modelValue?.__extra ?? {})

/** 占位符提示文本（避免在模板里直接写字面花括号，会被当成插值） */
const placeholderHint = '{{' + '字段key' + '}}'

/** 编辑文字用的弹窗状态 */
const editor = reactive({ visible: false, key: '', title: '', text: '' })

function isVisible(field, data) {
  const rule = field?.visibleWhen
  if (!rule) return true

  const value = data?.[rule.field]
  if (value === undefined || value === null || value === '') return false

  const allowed = rule.values ?? rule.in ?? []
  return Array.isArray(allowed) && allowed.includes(String(value))
}

function visibleFields(section) {
  return (section.fields ?? []).filter((field) => isVisible(field, props.modelValue))
}

/** 混排块用记录里改过的文字（若有），否则用模板原文 */
function displayField(field) {
  if (field?.type !== 'mixed') return field
  const override = contentOverrides.value[field.key]
  return override === undefined ? field : { ...field, content: override }
}

function setField(key, value) {
  emit('update:modelValue', { ...props.modelValue, [key]: value })
}

function patchKey(key, patch) {
  emit('update:modelValue', { ...props.modelValue, [key]: { ...(props.modelValue?.[key] ?? {}), ...patch } })
}

function openContentEditor(field) {
  editor.key = field.key
  editor.title = field.label + ' · 文字'
  editor.text = contentOverrides.value[field.key] ?? field.content ?? ''
  editor.visible = true
}

function saveContentEditor() {
  patchKey('__content', { [editor.key]: editor.text })
  editor.visible = false
}

function resetContent(field) {
  const next = { ...(props.modelValue?.__content ?? {}) }
  delete next[field.key]
  emit('update:modelValue', { ...props.modelValue, __content: next })
}

/** 追加一段自由说明（记录级，不改模板） */
function addParagraph(section) {
  const list = [...(extraTexts.value[section.key] ?? [])]
  list.push({ id: 'p' + Date.now() + Math.floor(Math.random() * 1000), text: '' })
  patchKey('__extra', { [section.key]: list })
}

function updateParagraph(section, index, text) {
  const list = [...(extraTexts.value[section.key] ?? [])]
  list[index] = { ...list[index], text }
  patchKey('__extra', { [section.key]: list })
}

function removeParagraph(section, index) {
  const list = [...(extraTexts.value[section.key] ?? [])]
  list.splice(index, 1)
  patchKey('__extra', { [section.key]: list })
}
</script>

<template>
  <div class="form-renderer">
    <section v-for="section in sections" :key="section.key" class="form-section">
      <h3 class="section-title">{{ section.title }}</h3>

      <div class="section-fields">
        <div
          v-for="field in visibleFields(section)"
          :key="field.key"
          class="field-cell"
          :class="{ 'is-full': ['text', 'textarea', 'table', 'mixed', 'group'].includes(field.type) }"
        >
          <div v-if="field.type === 'mixed' && !disabled" class="text-tools">
            <el-button link size="small" @click="openContentEditor(field)">编辑文字</el-button>
            <el-button
              v-if="contentOverrides[field.key] !== undefined"
              link
              size="small"
              type="info"
              @click="resetContent(field)"
            >恢复模板原文</el-button>
          </div>

          <FormFieldControl
            :field="displayField(field)"
            :data="modelValue"
            :disabled="disabled"
            :check="check"
            @set="setField"
          />
        </div>
      </div>

      <!-- 记录级自由段落 -->
      <div v-if="(extraTexts[section.key] ?? []).length || !disabled" class="extra-block">
        <div v-for="(para, i) in (extraTexts[section.key] ?? [])" :key="para.id" class="extra-row">
          <el-input
            v-if="!disabled"
            :model-value="para.text"
            type="textarea"
            :rows="2"
            placeholder="补充说明（仅本记录）"
            @update:model-value="(v) => updateParagraph(section, i, v)"
          />
          <p v-else class="extra-readonly">{{ para.text }}</p>
          <el-button v-if="!disabled" link type="danger" size="small" @click="removeParagraph(section, i)">删除</el-button>
        </div>
        <el-button v-if="!disabled" link size="small" @click="addParagraph(section)">＋ 添加说明段落</el-button>
      </div>
    </section>

    <el-dialog v-model="editor.visible" :title="editor.title" width="640px" append-to-body>
      <el-input v-model="editor.text" type="textarea" :rows="8" />
      <p class="editor-tip">文字中的 {{ placeholderHint }} 是控件占位，删除占位会让对应控件消失，建议保留。</p>
      <template #footer>
        <el-button @click="editor.visible = false">取消</el-button>
        <el-button type="primary" @click="saveContentEditor">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.form-section {
  margin-bottom: 18px;
}

.section-title {
  margin: 0 0 10px;
  padding-left: 8px;
  border-left: 4px solid var(--el-color-primary);
  font-size: 14px;
  font-weight: 700;
  color: var(--ot-text);
}

.section-fields {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 24px;
}

.field-cell.is-full {
  grid-column: 1 / -1;
}

.text-tools {
  display: flex;
  gap: 8px;
  margin-bottom: 2px;
}

.extra-block {
  margin-top: 8px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.extra-row {
  display: flex;
  align-items: flex-start;
  gap: 8px;
}

.extra-readonly {
  margin: 0;
  white-space: pre-wrap;
  line-height: 1.9;
}

.editor-tip {
  margin: 6px 0 0;
  font-size: 12px;
  color: var(--ot-text-faint);
}

@media (max-width: 900px) {
  .section-fields {
    grid-template-columns: 1fr;
  }
}
</style>
