<script setup>
/**
 * 项目信息：全公司共用的项目基础参数（消光系数、密度，后续可增列）。
 *
 * 设计要点
 * - 列是数据不是代码：新增一列只插一条列定义，不改表结构、不发版；
 * - 值留空即"未填"，不写 0 —— 0 与未填在下游计算里含义完全不同；
 * - 编辑先落本地草稿，点「保存」才提交：逐格请求既慢又容易半途失败。
 */
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { projectInfoApi } from '../../api'

const loading = ref(false)
const saving = ref(false)
const fields = ref([])
const rows = ref([])

/** projectId -> { key: value } 的编辑草稿 */
const draft = reactive({})
const dirty = ref(new Set())

const fieldDialog = reactive({ visible: false, busy: false, name: '', key: '', unit: '', dataType: 'number' })

const importDialog = reactive({ visible: false, busy: false, preview: [], result: null })
const fileInput = ref(null)

const dirtyCount = computed(() => dirty.value.size)

async function load() {
  loading.value = true

  try {
    const data = await projectInfoApi.get()
    fields.value = data.fields ?? []
    rows.value = data.rows ?? []

    for (const key of Object.keys(draft)) {
      delete draft[key]
    }

    for (const row of rows.value) {
      draft[row.projectId] = { ...row.values }
    }

    dirty.value = new Set()
  } catch (error) {
    ElMessage.error(error?.message || '加载项目信息失败')
  } finally {
    loading.value = false
  }
}

function markDirty(projectId) {
  dirty.value = new Set(dirty.value).add(projectId)
}

async function saveAll() {
  if (dirty.value.size === 0) return

  saving.value = true

  try {
    for (const projectId of dirty.value) {
      await projectInfoApi.saveValues(projectId, draft[projectId])
    }

    ElMessage.success(`已保存 ${dirty.value.size} 个项目的修改`)
    await load()
  } catch (error) {
    ElMessage.error(error?.message || '保存失败')
  } finally {
    saving.value = false
  }
}

function openFieldDialog() {
  Object.assign(fieldDialog, { visible: true, busy: false, name: '', key: '', unit: '', dataType: 'number' })
}

async function submitField() {
  if (!fieldDialog.name.trim()) {
    ElMessage.warning('请填写列名')
    return
  }

  fieldDialog.busy = true

  try {
    await projectInfoApi.createField({
      name: fieldDialog.name.trim(),
      key: fieldDialog.key.trim() || undefined,
      unit: fieldDialog.unit.trim(),
      dataType: fieldDialog.dataType,
    })

    ElMessage.success('列已添加')
    fieldDialog.visible = false
    await load()
  } catch (error) {
    ElMessage.error(error?.message || '添加失败')
  } finally {
    fieldDialog.busy = false
  }
}

function pickFile() {
  fileInput.value?.click()
}

async function onFile(event) {
  const file = event.target.files?.[0]
  event.target.value = ''
  if (!file) return

  importDialog.busy = true

  try {
    const parsed = JSON.parse(await file.text())
    const items = Array.isArray(parsed) ? parsed : parsed.items

    if (!Array.isArray(items)) {
      throw new Error('文件格式不对：应为 {"items": [ ... ]} 或一个数组。')
    }

    const { data } = await projectInfoApi.import({ items })
    importDialog.result = data
    importDialog.visible = true
    await load()
  } catch (error) {
    ElMessage.error(error?.message || '导入失败')
  } finally {
    importDialog.busy = false
  }
}

/** 导入模板：用当前真实的列名，用户填完就能直接导回来 */
function downloadSample() {
  const sample = {
    items: [
      {
        project: rows.value[0]?.project ?? 'QL2637',
        ...Object.fromEntries(fields.value.map((f) => [f.name, ''])),
      },
    ],
  }

  const blob = new Blob([JSON.stringify(sample, null, 2)], { type: 'application/json' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'project-info-import-sample.json'
  a.click()
  URL.revokeObjectURL(url)
}

onMounted(load)
</script>

<template>
  <div class="page project-info-page">
    <div class="page-head">
      <div>
        <h1 class="page-head__title">项目信息</h1>
        <p class="page-head__sub">
          项目级常用参数（消光系数、密度…），供记录与计算引用；列可随时新增
        </p>
      </div>

      <div class="page-head__actions">
        <el-button :disabled="importDialog.busy" @click="pickFile">导入</el-button>
        <el-button link type="primary" @click="downloadSample">下载导入模板</el-button>
        <el-button @click="openFieldDialog">新增列</el-button>
        <el-button type="primary" :loading="saving" :disabled="dirtyCount === 0" @click="saveAll">
          保存{{ dirtyCount ? `（${dirtyCount}）` : '' }}
        </el-button>
        <input ref="fileInput" type="file" accept=".json" hidden @change="onFile" />
      </div>
    </div>

    <div v-loading="loading" class="ot-panel info-panel">
      <el-table :data="rows" border size="small" style="width: 100%">
        <el-table-column prop="project" label="项目" width="180" fixed>
          <template #default="{ row }">
            <span class="project-code">{{ row.project }}</span>
            <span v-if="row.projectDisplay" class="project-cn">{{ row.projectDisplay }}</span>
          </template>
        </el-table-column>

        <el-table-column
          v-for="(field, index) in fields"
          :key="field.key"
          :label="field.unit ? `${field.name}（${field.unit}）` : field.name"
          :width="index < fields.length - 1 ? 240 : undefined"
          :min-width="index === fields.length - 1 ? 240 : undefined"
        >
          <template #default="{ row }">
            <el-input
              v-model="draft[row.projectId][field.key]"
              size="small"
              :placeholder="field.dataType === 'number' ? '未填' : ''"
              @input="markDirty(row.projectId)"
            />
          </template>
        </el-table-column>

        <template #empty>
          <div class="empty-state">
            <p>还没有项目。先在「实验记录」里导入或新建项目。</p>
          </div>
        </template>
      </el-table>
    </div>

    <!-- 新增列 -->
    <el-dialog v-model="fieldDialog.visible" title="新增列" width="460px">
      <el-form label-width="80px">
        <el-form-item label="列名" required>
          <el-input v-model="fieldDialog.name" placeholder="如 分子量" />
        </el-form-item>
        <el-form-item label="标识">
          <el-input v-model="fieldDialog.key" placeholder="英文键，如 molecularWeight（可留空）" />
        </el-form-item>
        <el-form-item label="单位">
          <el-input v-model="fieldDialog.unit" placeholder="如 kDa（可留空）" />
        </el-form-item>
        <el-form-item label="类型">
          <el-radio-group v-model="fieldDialog.dataType">
            <el-radio-button value="number">数值</el-radio-button>
            <el-radio-button value="text">文本</el-radio-button>
          </el-radio-group>
        </el-form-item>
      </el-form>

      <p class="dialog-hint">
        标识用于接口与导入脚本，留空则沿用列名；建议用英文，避免以后改名影响对接。
      </p>

      <template #footer>
        <el-button @click="fieldDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="fieldDialog.busy" @click="submitField">添加</el-button>
      </template>
    </el-dialog>

    <!-- 导入结果 -->
    <el-dialog v-model="importDialog.visible" title="导入结果" width="560px">
      <div v-if="importDialog.result">
        <p class="summary">
          共 {{ importDialog.result.total }} 条：新增
          <b>{{ importDialog.result.created }}</b>，更新
          <b>{{ importDialog.result.updated }}</b>，失败
          <b class="bad">{{ importDialog.result.failed?.length ?? 0 }}</b>
        </p>

        <el-table v-if="importDialog.result.failed?.length" :data="importDialog.result.failed" border size="small">
          <el-table-column prop="index" label="#" width="60" />
          <el-table-column prop="project" label="项目" min-width="140" />
          <el-table-column prop="message" label="失败原因" min-width="240" />
        </el-table>

        <p v-else class="ok">全部成功。</p>
      </div>

      <template #footer>
        <el-button type="primary" @click="importDialog.visible = false">知道了</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.project-info-page {
  padding: 12px 16px 16px;
  height: 100%;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.page-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 12px;
}

.page-head__actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.info-panel {
  width: 100%;
  box-sizing: border-box;
  padding: 12px;
  /* 列多起来会超出视口：让表格在自己的框里横向滚动，
     不要把整页拖出一条横向滚动条（整页横滚会让页头也一起移走） */
  overflow-x: auto;
}

.project-code {
  font-family: var(--ot-font-mono, ui-monospace, monospace);
  font-size: 12px;
  color: var(--ot-text-muted, #6b7280);
}

.project-cn {
  margin-left: 8px;
  font-size: 13px;
  color: var(--ot-text, #111827);
}

.dialog-hint {
  margin: 4px 0 0;
  font-size: 12px;
  color: var(--ot-text-faint, #94a3b8);
  line-height: 1.6;
}

.summary {
  margin: 0 0 10px;
}

.bad {
  color: #c0392b;
}

.ok {
  margin: 0;
  color: #2e7d32;
}
</style>
