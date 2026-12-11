<script setup>
import { computed } from 'vue'
import FormFieldControl from './FormFieldControl.vue'

/**
 * 表单渲染器：按模板 schema 渲染可编辑表单。
 *
 * 单向数据流：任何修改都通过 `update:modelValue` 抛出**整份新对象**，
 * 不在组件内改 props。表单数据天然是"整体保存"的语义，这样父组件
 * （记录页）只需要持有一份 data，保存/解析填入都简单直接。
 *
 * 每个字段的控件交给 FormFieldControl —— 分组容器里要递归放同样的控件，
 * 抽出来才能避免两套实现随时间漂移。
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

/**
 * 字段显示条件（visibleWhen）：控制字段取值落在 in 列表里才显示。
 * 取不到值按"不显示"处理，与服务端校验保持一致 —— 否则会出现
 * 界面上看不见、提交时却报"必填"的情况。
 */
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

function setField(key, value) {
  emit('update:modelValue', { ...props.modelValue, [key]: value })
}
</script>

<template>
  <div class="form-renderer">
    <section v-for="section in sections" :key="section.key" class="form-section">
      <h3 class="section-title">{{ section.title }}</h3>

      <div class="section-fields">
        <FormFieldControl
          v-for="field in visibleFields(section)"
          :key="field.key"
          :field="field"
          :data="modelValue"
          :disabled="disabled"
          :check="check"
          @set="setField"
        />
      </div>
    </section>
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

@media (max-width: 900px) {
  .section-fields {
    grid-template-columns: 1fr;
  }
}
</style>
