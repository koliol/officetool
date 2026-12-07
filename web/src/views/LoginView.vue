<script setup>
import { onMounted, reactive, ref } from 'vue'
import { ElMessage } from '../ui/message'
import { useAuthStore } from '../auth'
import { navigate } from '../router'

/**
 * 登录页。两条通道并列摆在用户面前：
 *   1. 域账号一键登录（Windows 集成认证，免输密码）
 *   2. 本地账户表单（域外机器、手机、keytab 过期时的兜底）
 *
 * 之所以不「自动尝试 SSO」：Negotiate 失败时后端返回的是一个没有内容的 401，
 * 浏览器会停在一张白页上。让用户主动点，失败时能回到本页并看到原因，
 * 比自动跳走再白屏好得多。
 */
const auth = useAuthStore()

const form = reactive({ userName: '', password: '' })
const busy = ref(false)
const ssoHint = ref(false)

/**
 * 用 IP 访问时域登录签不出票 —— Kerberos 是**按主机名签票**的，
 * SPN 绑定的是服务器的机器名，浏览器拿 IP 地址去协商，DC 直接拒绝。
 * 与其让用户点完按钮收到一个没有内容的 401，不如先告诉他怎么改。
 */
const isIpAccess = /^(\d{1,3}\.){3}\d{1,3}$/.test(window.location.hostname) || window.location.hostname.includes(':')

function loginSsoWarned() {
  if (isIpAccess) {
    ElMessage.warning(
      `域登录需要按机器名访问（当前是 ${window.location.hostname}）。请改用 http://<服务器主机名>:${window.location.port || 80} 打开后再试。`,
    )
  }

  loginSso()
}

onMounted(() => {
  // 上一轮点了「域账号登录」但没成功（多半是 DNS / keytab / 非域机器）
  ssoHint.value = auth.consumeSsoFailure()
})

function loginSso() {
  auth.goSso()
}

async function submit() {
  if (!form.userName.trim() || !form.password) {
    ElMessage.warning('请输入用户名与密码')
    return
  }

  busy.value = true
  try {
    await auth.login(form.userName.trim(), form.password)
    navigate('/', { replace: true })
  } catch (error) {
    // 后端刻意不区分「用户不存在」与「密码错误」，这里照原样展示
    ElMessage.error(error.friendlyMessage || '登录失败')
  } finally {
    busy.value = false
  }
}

async function retryDetect() {
  busy.value = true
  try {
    await auth.bootstrap()
    if (auth.authenticated) {
      navigate('/', { replace: true })
      return
    }
    ElMessage.warning('服务端仍要求登录')
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '连接失败')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="login-page">
    <div class="login-card">
      <div class="login-head">
        <span class="brand-mark login-mark">DZ</span>
        <div>
          <div class="login-title">DZJLB 检验记录（ELN）</div>
          <div class="login-sub">在线模板 · 检验记录 · PDF 提取</div>
        </div>
      </div>

      <el-alert
        v-if="!auth.authEnabled"
        type="success"
        :closable="false"
        show-icon
        title="服务端未启用鉴权"
        description="当前为内网可信形态，无需登录。"
        style="margin-bottom: 16px"
      />

      <el-alert
        v-else-if="ssoHint"
        type="warning"
        :closable="false"
        show-icon
        title="域认证未能完成"
        description="可能是本机未加入域、浏览器未把本站视为内网站点，或内网 DNS 解析不到服务器。可改用下方本地账户登录，或联系管理员。"
        style="margin-bottom: 16px"
      />

      <template v-if="auth.authEnabled">
        <el-alert
          v-if="isIpAccess"
          type="info"
          :closable="false"
          show-icon
          title="当前用 IP 地址访问，域登录签不出票"
          description="域认证按服务器主机名签票。要用域账号免密登录，请改用 http://<服务器主机名> 访问；用 IP 时请走下方本地账户。"
          style="margin-bottom: 12px"
        />

        <el-button
          type="primary"
          size="large"
          class="sso-button"
          :loading="busy"
          @click="loginSsoWarned"
        >
          <el-icon><Lock /></el-icon>&nbsp;使用域账号登录（免密码）
        </el-button>

        <div class="login-divider">
          <span>或使用本地账户</span>
        </div>

        <el-form :model="form" label-position="top" @submit.prevent="submit">
          <el-form-item label="用户名">
            <el-input
              v-model="form.userName"
              size="large"
              placeholder="本地账户登录名"
              autocomplete="username"
              @keyup.enter="submit"
            />
          </el-form-item>

          <el-form-item label="密码">
            <el-input
              v-model="form.password"
              type="password"
              size="large"
              placeholder="密码"
              show-password
              autocomplete="current-password"
              @keyup.enter="submit"
            />
          </el-form-item>

          <el-button type="primary" size="large" class="local-button" :loading="busy" @click="submit">
            登录
          </el-button>
        </el-form>
      </template>

      <el-button v-else type="primary" size="large" class="sso-button" :loading="busy" @click="retryDetect">
        进入系统
      </el-button>

      <div class="login-foot">
        忘记密码请联系管理员重置；域账户密码请在域控制器上修改。
      </div>
    </div>
  </div>
</template>

<style scoped>
/* 登录页是唯一"整屏深色"的页面：与顶栏同色，进来就知道自己在哪个系统里 */
.login-page {
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--ot-ink);
  background-image: linear-gradient(160deg, #0b1b2b 0%, #12283f 55%, #0b1b2b 100%);
}

.login-card {
  width: 420px;
  background: #fff;
  border-radius: 12px;
  border: 1px solid rgba(255, 255, 255, 0.12);
  padding: 32px 32px 24px;
  box-shadow: 0 24px 60px rgba(0, 0, 0, 0.45);
}

.login-head {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 24px;
  padding-bottom: 20px;
  border-bottom: 1px solid var(--ot-border-soft);
}

.login-mark {
  width: 38px;
  height: 38px;
  font-size: 15px;
  border-radius: 9px;
  flex: none;
}

.login-title {
  font-size: 19px;
  font-weight: 700;
  letter-spacing: 0.3px;
  color: var(--ot-text);
}

.login-sub {
  margin-top: 4px;
  font-size: 12.5px;
  color: var(--ot-text-faint);
}

.sso-button,
.local-button {
  width: 100%;
}

.login-divider {
  display: flex;
  align-items: center;
  color: var(--ot-text-faint);
  font-size: 12px;
  margin: 20px 0 16px;
}

.login-divider::before,
.login-divider::after {
  content: '';
  flex: 1;
  height: 1px;
  background: var(--ot-border-soft);
}

.login-divider span {
  padding: 0 10px;
}

.login-foot {
  margin-top: 20px;
  font-size: 12px;
  color: var(--ot-text-faint);
  text-align: center;
  line-height: 1.7;
}
</style>
