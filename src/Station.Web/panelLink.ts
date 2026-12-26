// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
export const validPanelId=(s:string)=>/^[0-9a-f]{32}$/i.test(s)

// Handle both normal URLs and MCSManager's hash router. Never import a key.
export function panelLink(text:string){
  let url:URL
  try{url=new URL(text.trim())}catch{return}
  if(!['http:','https:'].includes(url.protocol)||url.username||url.password||url.pathname!=='/')return
  const params=new URLSearchParams(url.search)
  const q=url.hash.indexOf('?')
  if(q>=0)for(const [key,value] of new URLSearchParams(url.hash.slice(q+1)))params.append(key,value)
  const read=(names:string[])=>{
    const found=new Set([...params].filter(([key])=>names.includes(key.toLowerCase())).map(([,value])=>value.trim().toLowerCase()))
    if(found.size>1)return ''
    return found.values().next().value
  }
  return {address:url.origin,daemon:read(['daemonid']),instance:read(['instanceid','uuid'])}
}

export function panelId(text:string,field:'daemon'|'instance'){
  const value=text.trim()
  const link=panelLink(value)
  if(link)return link[field]??''
  const match=value.match(/^(?:[?&]?(daemonId|instanceId|uuid)=)?([0-9a-f]{32})(?:&(?:instanceId|uuid|daemonId)(?:=.*)?)?$/i)
  if(!match||match[1]&&((field==='daemon')!==(match[1].toLowerCase()==='daemonid')))return value
  return match[2]
}

export function panelAddressError(address:string){
  if(!address)return '请填写面板地址'
  const link=panelLink(address)
  if(!link||address.replace(/\/$/,'')!==link.address&&/[?#]/.test(address))
    return '请填写面板根地址，或粘贴实例详情页的完整链接。'

  return ''
}
