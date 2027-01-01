<!-- SPDX-FileCopyrightText: 2027 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import {onUnmounted, ref} from 'vue'
import {Check, Copy} from 'lucide-vue-next'

const props=defineProps<{nickname:string|null,uid:string,href?:string,duplicate?:boolean}>()
const emit=defineEmits<{remember:[]}>()
const label=ref<HTMLElement>()
const result=ref('')
let timer:number
async function copy(){
  clearTimeout(timer)
  try {
    await navigator.clipboard.writeText(props.uid)
    result.value='已复制'
  } catch {
    if(!label.value)return
    const range=document.createRange()
    range.selectNodeContents(label.value)
    const selection=window.getSelection()
    selection?.removeAllRanges()
    selection?.addRange(range)
    result.value='请手动复制'
  }
  timer=window.setTimeout(()=>result.value='',2200)
}
onUnmounted(()=>clearTimeout(timer))
</script>

<template>
  <div class="row player-identity">
    <span class="avatar" aria-hidden="true">{{Array.from(nickname||'')[0]||'#'}}</span>
    <div>
      <a v-if="href" :href="href" class="nick" @click="emit('remember')">{{nickname||'未记录昵称'}}</a>
      <b v-else>{{nickname||'未记录昵称'}}</b>
      <small class="player-id">UID <span ref="label">{{uid}}</span>
        <button type="button" class="plain" @click="copy" :aria-label="'复制 UID '+uid" title="复制 UID">
          <Check v-if="result==='已复制'"/><Copy v-else/>
        </button>
        <span role="status">{{result}}</span>
      </small>
      <small class="namesake" v-if="duplicate">有同名玩家，请核对 UID</small>
    </div>
  </div>
</template>
