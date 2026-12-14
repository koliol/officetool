<script setup>
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useAppStore } from './store'
import { useAuthStore } from './auth'
import { current, href, navigate } from './router'
import { pushNotice } from './ui/notices'
import LoginView from './views/LoginView.vue'
import ForbiddenView from './views/ForbiddenView.vue'
import WorkspaceView from './views/WorkspaceView.vue'
import DebugTiming from './components/DebugTiming.vue'
import RecordPrintView from './views/RecordPrintView.vue'
import RecordView from './views/RecordView.vue'
import TemplatesView from './views/TemplatesView.vue'
import TemplateEditorView from './views/TemplateEditorView.vue'
import LegacyFilesView from './views/LegacyFilesView.vue'
import TrashView from './views/TrashView.vue'
import TokensView from './views/TokensView.vue'
import AdminUsersView from './views/admin/UsersView.vue'
import AdminGroupsView from './views/admin/GroupsView.vue'
import AdminAclView from './views/admin/AclView.vue'
import AdminRulesView from './views/admin/AdminRulesView.vue'
import AdminInstrumentsView from './views/admin/InstrumentsView.vue'
import AdminTrashItemsView from './views/admin/TrashItemsView.vue'
import ProjectInfoView from './views/database/ProjectInfoView.vue'
import ChangePasswordDialog from './components/ChangePasswordDialog.vue'
import NoticeStack from './components/NoticeStack.vue'

const store = useAppStore()
const auth = useAuthStore()

const initError = ref('')
const passwordDialog = ref(false)

/**
 * 顶栏分三层（参照 v1.3.5）：
 *   一级 = 日常入口（记录中心 / 模板库 / 历史文件 / 回收站），胶囊式标签；
 *   二级 = 「管理」下拉（用户/组/授权/规则）—— 管理员才出现，低频不占位；
 *   三级 = 账号菜单（访问令牌 / 修改密码 / 退出登录）。
 * 依据是点击频次：越底层越不该占固定位置。
 */
const primaryNav = computed(() =>
  [
    { path: '/', label: '实验记录' },
    { path: '/templates', label: '记录模板' },
    {
      // 数据库：项目常用信息与仪器台账。二者都是"全公司共用的基础数据"，
      // 放在同一入口下，避免一级导航被基础数据挤满。
      path: '/database/project-info',
      label: '数据库',
      children: [
        { path: '/database/project-info', label: '项目信息', visible: !auth.authEnabled || auth.canAdmin },
        { path: '/database/instruments', label: '仪器信息', visible: !auth.authEnabled || auth.canAdmin },
      ].filter((child) => child.visible !== false),
    },
    { path: '/trash', label: '回收站', visible: auth.canAnyManage },
  ].filter((item) => item.visible !== false),
)

/** 一级项是否处于激活态：路径相等，或当前页是它的子项 */
function isNavActive(item) {
  if (view.value === item.path) return true
  return (item.children ?? []).some((child) => child.path === view.value)
}

/** 当前激活的一级项的子菜单（没有则为空） */
const activeChildren = computed(() => {
  const parent = primaryNav.value.find((item) => isNavActive(item))
  return parent?.children ?? []
})

const adminNav = computed(() =>
  [
    { path: '/admin/users', label: '用户管理' },
    { path: '/admin/groups', label: '用户组' },
    { path: '/admin/acl', label: '授权配置' },
    { path: '/admin/rules', label: '提取规则' },
  ].filter(() => auth.authEnabled && auth.canAdmin),
)

/** 当前在管理页时，给「管理」按钮加激活态 —— 否则点进去看不出自己在哪 */
const inAdmin = computed(() => adminNav.value.some((item) => item.path === view.value))

const view = computed(() => current.path)

/**
 * 工作区数据初始化。
 *
 * 必须在确认身份之后再调：`/api/system/config` 与 `/api/projects/tree`
 * 都要求已认证，未登录时打过去只会拿到 401。
 */
async function ensureWorkspace() {
  // 强制改密期间服务端只放行 /api/auth/*，此时去拉项目树只会得到一串 409。
  // 等改完密码（页面会重载）再加载数据。
  if (!auth.authenticated || auth.mustChangePassword || store.config) {
    return
  }

  try {
    await store.init()
  } catch (error) {
    initError.value = error.friendlyMessage || '工作区初始化失败'
    pushNotice({
      key: 'init-error',
      type: 'error',
      title: '工作区初始化失败',
      description: `${initError.value}。项目与文件列表可能为空，可刷新重试。`,
      actionLabel: '重新加载',
      onAction: () => window.location.reload(),
    })
  }
}

onMounted(async () => {
  try {
    await auth.bootstrap()
  } catch (error) {
    initError.value = error.friendlyMessage || '无法连接到服务端'
    pushNotice({
      key: 'boot-error',
      type: 'error',
      title: '无法连接到服务端',
      description: `${initError.value}。请确认服务已启动、网络可达，然后刷新页面。`,
      actionLabel: '刷新',
      onAction: () => window.location.reload(),
    })
  }

  await ensureWorkspace()

  // 首次登录被要求改密：直接弹出来。藏在菜单里等于没做，
  // 引导出来的初始密码会被一直用下去。
  if (auth.authenticated && auth.mustChangePassword) {
    passwordDialog.value = true
  }
})

/**
 * 服务端拒绝（409 must_change_password）时立刻弹出改密窗口。
 *
 * 只靠启动时的判断不够：管理员可以在会话中途把某人标记为"必须改密"，
 * 也可以有人直接用带旧状态的页面继续操作 —— 那些请求都会被服务端拦下，
 * 必须在第一次被拦时就告诉用户该做什么。
 */
function onMustChangePassword() {
  auth.mustChangePassword = true
  passwordDialog.value = true
}

window.addEventListener('dzjlb:must-change-password', onMustChangePassword)
onUnmounted(() => {
  window.removeEventListener('dzjlb:must-change-password', onMustChangePassword)
})

watch(
  () => auth.authenticated,
  async (ok) => {
    if (!ok) {
      return
    }

    await ensureWorkspace()

    if (auth.mustChangePassword) {
      passwordDialog.value = true
    }
  },
)

// 权限表加载失败：按最小权限渲染 + 悬浮提示（不再用内联横幅把页面顶下去）
watch(
  () => auth.accessError,
  (message) => {
    if (!message) {
      return
    }

    pushNotice({
      key: 'access-error',
      type: 'warning',
      title: '未能加载权限信息',
      description: `${message}。页面已按最小权限呈现，部分按钮不可见；刷新可重试。`,
      actionLabel: '刷新',
      onAction: () => window.location.reload(),
    })
  },
  { immediate: true },
)

/**
 * 路由守卫。
 *
 * 没有做成「跳转前中间件」，而是做成对当前路由的响应式校验：
 * 用户可能通过改地址栏、刷新、点链接等任意方式到达任何路径，
 * 只在跳转时判一次会漏。这里每次状态变化都重新校验，兜住所有入口。
 */
watch(
  () => [current.path, auth.ready, auth.authenticated, auth.canAdmin],
  () => {
    if (!auth.ready) {
      return
    }

    if (!auth.authenticated) {
      if (current.path !== '/login') {
        navigate('/login', { replace: true })
      }
      return
    }

    // 已登录却停在登录页：直接送进工作台，避免出现「登录了但页面还是登录框」
    if (current.path === '/login') {
      navigate('/', { replace: true })
      return
    }

    // 鉴权关闭时，令牌页与三个管理页没有意义（后端会 401/409）：
    // 直接回工作台，而不是把人送到一个只会报错的页面或"无权访问"。
    if (!auth.authEnabled && (current.admin || current.path === '/me/tokens')) {
      navigate('/', { replace: true })
      return
    }

    if (current.admin && !auth.canAdmin) {
      navigate('/forbidden', { replace: true })
    }
  },
  { immediate: true },
)
</script>

<template>
  <div v-if="!auth.ready" class="boot">
    <el-icon class="is-loading" :size="24"><Loading /></el-icon>
    <span>正在加载…</span>
  </div>

  <LoginView v-else-if="!auth.authenticated" />

  <!-- 打印页不渲染顶栏与导航：纸面版式不受应用外壳影响 -->
  <RecordPrintView v-else-if="view === '/print-record'" />

  <div v-else class="app-shell">
    <header class="app-header">
      <div class="brand">
        <span class="brand-mark">DZ</span>
        <span>DZJLB 检验记录</span>
      </div>

      <!--
        用原生 <a> + hash 链接做导航：零额外依赖，右键「在新标签打开」也能用，
        刷新后位置不丢。比给 el-menu 挂 router 更稳，也不用引入路由库。
      -->
      <nav class="app-nav" :class="{ 'has-sub': activeChildren.length > 0 }">
        <a
          v-for="item in primaryNav"
          :key="item.path"
          class="nav-item"
          :class="{ 'is-active': isNavActive(item) }"
          :href="href(item.path)"
        >
          {{ item.label }}
        </a>

      </nav>

      <div class="header-right">
        <!-- 全局搜索：只在记录中心有意义，其它页面没有可筛的列表 -->
        <el-input
          v-if="view === '/'"
          :model-value="store.keyword"
          class="header-search"
          placeholder="搜索记录号 / 标题 / 模板"
          clearable
          @update:model-value="store.setKeyword"
        >
          <template #prefix>
            <el-icon><Search /></el-icon>
          </template>
        </el-input>

        <span v-if="!auth.authEnabled" class="header-flag is-warn">鉴权未启用</span>

        <el-dropdown v-if="adminNav.length" trigger="click">
          <span class="header-menu" :class="{ 'is-active': inAdmin }">
            <el-icon><Setting /></el-icon>
            管理
            <el-icon><ArrowDown /></el-icon>
          </span>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item
                v-for="item in adminNav"
                :key="item.path"
                :disabled="view === item.path"
                @click="navigate(item.path)"
              >
                {{ item.label }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>

        <el-dropdown trigger="click">
          <span class="user-chip">
            <el-icon><User /></el-icon>
            {{ auth.displayLabel }}
            <el-icon><ArrowDown /></el-icon>
          </span>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item disabled>
                {{ auth.userName || '匿名' }}
                <template v-if="auth.isSystemAdmin">（超级管理员）</template>
                <template v-else-if="auth.isAd">（域账户）</template>
              </el-dropdown-item>
              <el-dropdown-item v-if="auth.authEnabled" divided @click="navigate('/me/tokens')">
                访问令牌
              </el-dropdown-item>
              <el-dropdown-item @click="passwordDialog = true">修改密码</el-dropdown-item>
              <el-dropdown-item divided @click="auth.logout()">退出登录</el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </header>

    <!-- 二级标签：与一级导航分开一行，避免挤压搜索框、也避免换行把内容顶下去 -->
    <div v-if="activeChildren.length" class="subnav">
      <a
        v-for="child in activeChildren"
        :key="child.path"
        class="subnav__item"
        :class="{ 'is-active': view === child.path }"
        :href="href(child.path)"
      >
        {{ child.label }}
      </a>
    </div>

    <div class="app-body">
      <div class="app-view">
        <WorkspaceView v-if="view === '/'" />

        <RecordView v-else-if="view === '/record'" />

        <TemplatesView v-else-if="view === '/templates'" />

        <TemplateEditorView v-else-if="view === '/template-editor'" />

        <LegacyFilesView v-else-if="view === '/legacy-files'" />

        <TrashView v-else-if="view === '/trash'" />

        <ProjectInfoView v-else-if="view === '/database/project-info'" />

        <AdminInstrumentsView
          v-else-if="view === '/database/instruments' || view === '/admin/instruments'"
        />

        <AdminTrashItemsView v-else-if="view === '/admin/trash-items'" />

        <TokensView v-else-if="view === '/me/tokens'" />

        <AdminUsersView v-else-if="view === '/admin/users'" />

        <AdminGroupsView v-else-if="view === '/admin/groups'" />

        <AdminAclView v-else-if="view === '/admin/acl'" />

        <AdminRulesView v-else-if="view === '/admin/rules'" />

        <ForbiddenView v-else-if="view === '/forbidden'" />

        <el-result
          v-else
          icon="warning"
          title="页面不存在"
          sub-title="地址可能已失效，请从上方导航进入。"
        >
          <template #extra>
            <el-button type="primary" @click="navigate('/')">回到工作台</el-button>
          </template>
        </el-result>
      </div>
    </div>

    <!-- 状态类提示：悬浮、可关闭、不占布局 -->
    <NoticeStack />

    <ChangePasswordDialog v-model:visible="passwordDialog" :forced="auth.mustChangePassword" />

    <!-- 仅 #/?debug=1 时出现：导航耗时读数 -->
    <DebugTiming />
  </div>
</template>

<style scoped>
.boot {
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  color: var(--ot-text-muted);
}

.app-nav {
  display: flex;
  align-items: center;
  gap: 2px;
}

.subnav {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 16px;
  background: var(--ot-surface, #fff);
  border-bottom: 1px solid var(--ot-border, #e5e7eb);
}

.subnav__item {
  padding: 5px 12px;
  border-radius: 999px;
  font-size: 13px;
  line-height: 1.4;
  color: var(--ot-text-muted, #6b7280);
  text-decoration: none;
  white-space: nowrap;
  transition: background-color 150ms ease, color 150ms ease;
}

.subnav__item:hover {
  color: var(--ot-text, #111827);
  background: var(--ot-fill-weak, #f3f4f6);
}

.subnav__item.is-active {
  color: var(--ot-text, #111827);
  background: var(--ot-fill, #e5e7eb);
  font-weight: 600;
}

.nav-item {
  position: relative;
  color: #cbd5e1;
  text-decoration: none;
  font-size: 13.5px;
  font-weight: 600;
  padding: 8px 12px;
  border-radius: 6px;
  white-space: nowrap;
  transition: color 0.15s, background-color 0.15s;
}

.nav-item:hover {
  color: #fff;
  background: var(--ot-ink-2);
}

/* 当前页：白色文字 + 底部 2px 亮蓝短线，比"整块高亮"更容易和悬停区分 */
.nav-item.is-active {
  color: #fff;
  background: var(--ot-ink-2);
}

.nav-item.is-active::after {
  content: '';
  position: absolute;
  left: 12px;
  right: 12px;
  bottom: -1px;
  height: 2px;
  border-radius: 1px;
  background: #60a5fa;
}

.header-flag {
  font-size: 11.5px;
  font-weight: 700;
  letter-spacing: 0.3px;
  padding: 3px 9px;
  border-radius: 999px;
  border: 1px solid #33506e;
  color: #cbd5e1;
}

.header-flag.is-warn {
  border-color: #b45309;
  background: #7c2d12;
  color: #fed7aa;
}

.user-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: #e2e8f0;
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
  outline: none;
  padding: 6px 10px;
  border-radius: 6px;
}

.header-menu {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  color: #cbd5e1;
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
  outline: none;
  padding: 6px 10px;
  border-radius: 6px;
}

.header-menu:hover,
.header-menu.is-active {
  color: #fff;
  background: var(--ot-ink-2);
}

.header-search {
  width: 230px;
}

.header-search :deep(.el-input__wrapper) {
  background: var(--ot-ink-2);
  box-shadow: none;
  border: 1px solid #33506e;
}

.header-search :deep(.el-input__inner) {
  color: #e2e8f0;
}

.header-search :deep(.el-input__inner::placeholder) {
  color: #7f9ab5;
}

.user-chip:hover {
  color: #fff;
  background: var(--ot-ink-2);
}
</style>
