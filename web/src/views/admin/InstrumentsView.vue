<script setup>
/**
 * 仪器台账：全公司共用的一张表，所有模板的「型号 / 编号」都引用这里。
 *
 * 刻意只做四件事：看、加、改、停用。没有删除 ——
 * 历史记录里引用过的编号一旦删掉，那些记录就指向不存在的仪器，
 * 所以"不用了"应该是停用，而不是删除。
 */
import { onMounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { instrumentApi } from '../../api'
import ImportPanel from '../../components/eln/ImportPanel.vue'

const rows = ref([])
const loading = ref(false)
const includeDisabled = ref(false)
const keyword = ref('')

const dialogVisible = ref(false)
const editing = ref(null)
const form = reactive({
  model: '', serialNo: '', alias: '', remark: '', isActive: true, detectors: '', checkScope: '',
})

/** 检项范围：逗号/顿号分隔的检项编码；留空 = 通用仪器，所有检项都能选 */
function normalizeScope(value) {
  return (value ?? '')
    .split(/[、,;，；]/)
    .map((x) => x.trim().toUpperCase())
    .filter(Boolean)
    .join(',')
}

async function reload() {
  loading.value = true

  try {
    rows.value = await instrumentApi.list({
      keyword: keyword.value || undefined,
      includeDisabled: includeDisabled.value,
    })
  } catch (error) {
    ElMessage.error(error?.message || '加载仪器台账失败')
  } finally {
    loading.value = false
  }
}

function openCreate() {
  editing.value = null
  Object.assign(form, {
    model: '', serialNo: '', alias: '', remark: '', isActive: true, detectors: '', checkScope: '',
  })
  dialogVisible.value = true
}

function openEdit(row) {
  editing.value = row
  Object.assign(form, {
    model: row.model,
    serialNo: row.serialNo,
    alias: row.alias ?? '',
    remark: row.remark,
    isActive: row.isActive,
    detectors: (row.detectors ?? []).join('、'),
    checkScope: row.checkScope ?? '',
  })
  dialogVisible.value = true
}

async function submit() {
  if (!form.model.trim() || !form.serialNo.trim()) {
    ElMessage.warning('型号与编号都不能为空')
    return
  }

  const body = {
    model: form.model.trim(),
    serialNo: form.serialNo.trim(),
    alias: form.alias.trim(),
    remark: form.remark.trim(),
    isActive: form.isActive,
    detectors: form.detectors
      .split(/[、,;，；]/)
      .map((d) => d.trim())
      .filter(Boolean),
    checkScope: normalizeScope(form.checkScope),
  }

  try {
    if (editing.value) {
      await instrumentApi.update(editing.value.id, body)
      ElMessage.success('已保存')
    } else {
      await instrumentApi.create(body)
      ElMessage.success('已新增')
    }

    dialogVisible.value = false
    await reload()
  } catch (error) {
    ElMessage.error(error?.message || '保存失败')
  }
}

async function toggle(row) {
  try {
    await instrumentApi.update(row.id, {
      model: row.model,
      serialNo: row.serialNo,
      alias: row.alias ?? '',
      remark: row.remark,
      isActive: !row.isActive,
      detectors: row.detectors ?? [],
      checkScope: row.checkScope ?? '',
    })
    await reload()
  } catch (error) {
    ElMessage.error(error?.message || '操作失败')
  }
}

onMounted(reload)
</script>

<template>
  <div class="inst-page">
    <div class="inst-toolbar">
      <el-input
        v-model="keyword"
        placeholder="按型号或编号搜索"
        clearable
        style="max-width: 240px"
        @keyup.enter="reload"
        @clear="reload"
      />
      <el-button @click="reload">查询</el-button>
      <el-checkbox v-model="includeDisabled" @change="reload">显示已停用</el-checkbox>
      <div class="spacer" />
      <ImportPanel kind="instruments" label="导入仪器" @done="reload" />
      <el-button type="primary" @click="openCreate">新增仪器</el-button>
    </div>

    <el-table :data="rows" v-loading="loading" border size="small">
      <el-table-column prop="model" label="型号" min-width="200" />
      <el-table-column prop="serialNo" label="编号" min-width="160" />
      <el-table-column prop="alias" label="常用名" min-width="150" />
      <el-table-column label="检测器" min-width="160">
        <template #default="{ row }">{{ (row.detectors ?? []).join('-') }}</template>
      </el-table-column>
      <el-table-column label="适用检项" min-width="180">
        <template #default="{ row }">
          <el-tag v-if="!row.checkScope" type="info" size="small">通用</el-tag>
          <span v-else>{{ row.checkScope }}</span>
        </template>
      </el-table-column>
      <el-table-column prop="remark" label="备注" min-width="200" />
      <el-table-column label="状态" width="90">
        <template #default="{ row }">
          <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
            {{ row.isActive ? '在用' : '停用' }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="操作" width="170">
        <template #default="{ row }">
          <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
          <el-button link :type="row.isActive ? 'warning' : 'success'" @click="toggle(row)">
            {{ row.isActive ? '停用' : '启用' }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <el-dialog v-model="dialogVisible" :title="editing ? '编辑仪器' : '新增仪器'" width="460px">
      <el-form label-width="80px">
        <el-form-item label="型号">
          <el-input v-model="form.model" placeholder="如 Waters e2695" />
        </el-form-item>
        <el-form-item label="编号">
          <el-input v-model="form.serialNo" placeholder="内部编号/资产号" />
        </el-form-item>
        <el-form-item label="常用名">
          <el-input v-model="form.alias" placeholder="如 e2695-1 号机" />
        </el-form-item>
        <el-form-item label="检测器">
          <el-input v-model="form.detectors" placeholder="多种用顿号分隔，如 2489、2998" />
        </el-form-item>
        <el-form-item label="适用检项">
          <el-input
            v-model="form.checkScope"
            placeholder="如 NGLYCAN,PROA；留空=通用仪器"
          />
          <div class="form-hint">逗号/顿号分隔的检项编码；留空则所有检项都能选。常用：NGLYCAN 糖型、PROA 表达量、INSOLUBLE 不溶性微粒</div>
        </el-form-item>
        <el-form-item label="备注">
          <el-input v-model="form.remark" type="textarea" :rows="2" />
        </el-form-item>
        <el-form-item label="在用">
          <el-switch v-model="form.isActive" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" @click="submit">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.inst-page {
  padding: 16px;
}

.inst-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 12px;
}

.spacer {
  flex: 1;
}

.form-hint {
  font-size: 12px;
  line-height: 1.5;
  color: var(--el-text-color-secondary, #909399);
  padding-top: 4px;
}
</style>
