// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
// Each locale is complete. Keep the language names in their native script.
(function () {
'use strict';
const keys = 'language|title|home|who|what|contacts|empty|loading|failure|retry|close|back|guide|server|time|reason|note|copyDraft|copy|copied|manual|group|email|web|other|required|open'.split('|');
const messages = {
'zh-CN':'简体中文|玩家申诉与联系方式|返回首页|全局封禁由中心复核。可请服主或获授权的管理成员代交申诉。本服处罚请联系对应服主。|请准备游戏 UID、服名、处罚时间、申诉理由和相关证据。|申诉渠道|暂未公布联系方式，请联系所在服服主。|正在获取联系方式…|暂时无法读取联系方式。|重试|收起|返回登录|填写申诉说明|服务器名称|处罚时间与时区|申诉理由|填写后复制说明，附上证据，通过上方渠道自行发送。本页只在本机整理内容，复制后不会自动提交。|复制申诉说明|复制|已复制|请长按或选中文字手动复制。|维权群|邮箱|网址|其他|请填写所有字段。|打开',
'zh-TW':'繁體中文|玩家申訴與聯絡方式|返回首頁|全域封鎖由管理中心複核。可請服主或獲授權的管理員代為申訴。單一伺服器的處分請聯絡該服服主。|請準備遊戲 UID、伺服器名稱、處分時間、申訴理由及相關證據。|申訴管道|暫無公開聯絡方式，請聯絡服主。|正在取得聯絡方式…|暫時無法取得聯絡方式。|重試|收合|返回登入|填寫申訴說明|伺服器名稱|處分時間與時區|申訴理由|請複製說明並附上證據，透過上方管道自行傳送。內容只在本機整理，複製後不會自動送出。|複製申訴說明|複製|已複製|請長按或選取文字手動複製。|申訴群組|電子信箱|網站|其他|請填寫所有欄位。|開啟',
en:'English|Player appeals and contacts|Home|The central team reviews global bans. A server owner or authorized moderator can appeal for you. For local penalties, contact the server owner.|Have your game UID, server name, time of the penalty, reason for appeal and evidence ready.|Appeal channels|No contacts are listed. Please contact the server owner.|Loading contacts…|Contacts are temporarily unavailable.|Retry|Close|Back to login|Draft an appeal|Server name|Penalty date, time and time zone|Reason for appeal|Copy your draft, attach evidence and send it using a channel above. The draft stays on this device. Copying does not submit it.|Copy appeal|Copy|Copied|Press and hold or select the text to copy it manually.|Appeals group|Email|Website|Other|Please fill in all fields.|Open',
ru:'Русский|Обжалование и контакты|На главную|Глобальные блокировки рассматривает администрация центра. Владелец сервера или уполномоченный модератор может подать апелляцию за вас. По местным санкциям обратитесь к владельцу сервера.|Подготовьте UID игрока, название сервера, время наказания, причину обжалования и доказательства.|Куда обратиться|Контакты не указаны. Обратитесь к владельцу сервера.|Загрузка контактов…|Не удалось загрузить контакты.|Повторить|Свернуть|Вернуться ко входу|Составить апелляцию|Название сервера|Дата, время наказания и часовой пояс|Причина обжалования|Скопируйте текст, приложите доказательства и отправьте по одному из указанных выше каналов. Черновик остаётся на устройстве. При копировании ничего не отправляется.|Скопировать апелляцию|Копировать|Скопировано|Нажмите и удерживайте текст или выделите его и скопируйте вручную.|Группа для апелляций|Эл. почта|Сайт|Другое|Заполните все поля.|Открыть',
fr:'Français|Contester une sanction|Accueil|L’équipe centrale examine les bannissements globaux. Un propriétaire de serveur ou un modérateur habilité peut déposer un recours pour vous. Pour une sanction locale, contactez le propriétaire du serveur.|Préparez votre UID de jeu, le nom du serveur, la date et l’heure de la sanction, le motif du recours et vos preuves.|Contacts pour les recours|Aucun contact indiqué. Adressez-vous au propriétaire du serveur.|Chargement des contacts…|Contacts temporairement indisponibles.|Réessayer|Fermer|Retour à la connexion|Rédiger un recours|Nom du serveur|Date, heure et fuseau horaire de la sanction|Motif du recours|Copiez le texte, joignez vos preuves et envoyez le tout via un des contacts ci-dessus. Le brouillon reste sur votre appareil. La copie ne l’envoie pas.|Copier le recours|Copier|Copié|Appuyez longuement ou sélectionnez le texte pour le copier manuellement.|Groupe de recours|E-mail|Site web|Autre|Remplissez tous les champs.|Ouvrir',
es:'Español|Apelaciones y contacto|Inicio|El equipo central revisa los bloqueos globales. El propietario del servidor o un moderador autorizado puede apelar en tu nombre. Para sanciones locales, contacta con el propietario del servidor.|Prepara tu UID de juego, el nombre del servidor, la fecha y hora de la sanción, el motivo de la apelación y las pruebas.|Canales de apelación|No hay contactos publicados. Consulta al propietario del servidor.|Cargando contactos…|No se pudieron cargar los contactos.|Reintentar|Cerrar|Volver al inicio de sesión|Redactar una apelación|Nombre del servidor|Fecha, hora y zona horaria de la sanción|Motivo de la apelación|Copia el texto, adjunta las pruebas y envíalo por uno de los canales indicados. El borrador se queda en tu dispositivo. Copiarlo no lo envía.|Copiar apelación|Copiar|Copiado|Mantén pulsado o selecciona el texto para copiarlo manualmente.|Grupo de apelaciones|Correo electrónico|Sitio web|Otro|Completa todos los campos.|Abrir',
de:'Deutsch|Einspruch und Kontakt|Startseite|Das zentrale Team prüft globale Sperren. Serverbetreiber oder autorisierte Moderatoren können Einspruch für dich einlegen. Bei lokalen Sanktionen wende dich an den Serverbetreiber.|Halte deine Spiel-UID, den Servernamen, den Zeitpunkt der Sanktion, deine Begründung und Belege bereit.|Kontakt für Einsprüche|Keine Kontakte angegeben. Wende dich an den Serverbetreiber.|Kontakte werden geladen…|Kontakte derzeit nicht verfügbar.|Erneut versuchen|Schließen|Zurück zur Anmeldung|Einspruch verfassen|Servername|Datum, Uhrzeit und Zeitzone der Sanktion|Begründung|Kopiere den Text, füge Belege hinzu und sende alles an einen der obigen Kontakte. Der Entwurf bleibt auf diesem Gerät. Kopieren versendet ihn nicht.|Einspruch kopieren|Kopieren|Kopiert|Text gedrückt halten oder markieren und manuell kopieren.|Einspruchsgruppe|E-Mail|Website|Sonstiges|Bitte alle Felder ausfüllen.|Öffnen',
pt:'Português|Recursos e contatos|Início|A equipe central analisa os banimentos globais. O dono do servidor ou um moderador autorizado pode recorrer por você. Para punições locais, procure o dono do servidor.|Tenha em mãos seu UID no jogo, o nome do servidor, a data e hora da punição, o motivo do recurso e as provas.|Canais de recurso|Nenhum contato disponível. Procure o dono do servidor.|Carregando contatos…|Não foi possível carregar os contatos.|Tentar novamente|Fechar|Voltar ao login|Redigir recurso|Nome do servidor|Data, hora e fuso horário da punição|Motivo do recurso|Copie o texto, anexe as provas e envie por um dos canais acima. O rascunho fica neste dispositivo. Copiar não envia o recurso.|Copiar recurso|Copiar|Copiado|Pressione e segure ou selecione o texto para copiar manualmente.|Grupo de recursos|E-mail|Site|Outro|Preencha todos os campos.|Abrir',
ja:'日本語|異議申し立てと連絡先|ホームへ|全体のアクセス禁止は運営本部が審査します。サーバー所有者または権限のある管理者に代理申請を依頼できます。個別の処分は対象サーバーの所有者にご相談ください。|ゲームの UID、サーバー名、処分日時、申し立ての理由、証拠をご用意ください。|お問い合わせ先|連絡先は未登録です。サーバー所有者にご相談ください。|連絡先を取得中…|連絡先を取得できませんでした。|再試行|閉じる|ログインに戻る|申し立て文を作成|サーバー名|処分日時とタイムゾーン|申し立ての理由|文章をコピーし、証拠を添えて上記の連絡先に送信してください。下書きは端末内で作成され、コピーしても送信されません。|申し立て文をコピー|コピー|コピーしました|長押しまたは文字を選択して手動でコピーしてください。|申し立てグループ|メール|ウェブサイト|その他|すべての項目を入力してください。|開く',
ko:'한국어|이의 신청 및 연락처|홈으로|전체 서버 차단은 중앙 운영팀이 검토합니다. 서버 소유자 또는 권한이 있는 관리자가 대신 신청할 수 있습니다. 개별 서버 제재는 해당 서버 소유자에게 문의하세요.|게임 UID, 서버 이름, 제재 시각, 이의 신청 사유와 증거를 준비하세요.|이의 신청 채널|등록된 연락처가 없습니다. 서버 소유자에게 문의하세요.|연락처 불러오는 중…|연락처를 불러올 수 없습니다.|다시 시도|닫기|로그인으로 돌아가기|이의 신청서 작성|서버 이름|제재 날짜, 시각 및 시간대|이의 신청 사유|내용을 복사한 후 증거를 첨부하여 위 채널로 보내세요. 초안은 이 기기에서만 작성되며 복사해도 제출되지 않습니다.|신청서 복사|복사|복사됨|길게 누르거나 텍스트를 선택하여 직접 복사하세요.|이의 신청 그룹|이메일|웹사이트|기타|모든 항목을 입력하세요.|열기',
id:'Bahasa Indonesia|Banding dan kontak|Beranda|Tim pusat meninjau pemblokiran global. Pemilik server atau moderator yang berwenang dapat mengajukan banding untuk Anda. Untuk sanksi lokal, hubungi pemilik server.|Siapkan UID gim, nama server, waktu sanksi, alasan banding, dan bukti.|Saluran banding|Belum ada kontak. Hubungi pemilik server.|Memuat kontak…|Kontak tidak dapat dimuat.|Coba lagi|Tutup|Kembali ke login|Tulis banding|Nama server|Tanggal, waktu, dan zona waktu sanksi|Alasan banding|Salin draf, lampirkan bukti, lalu kirim melalui salah satu saluran di atas. Draf hanya ada di perangkat ini. Menyalin tidak mengirimkannya.|Salin banding|Salin|Disalin|Tekan lama atau pilih teks untuk menyalinnya secara manual.|Grup banding|Email|Situs web|Lainnya|Isi semua kolom.|Buka',
tr:'Türkçe|İtiraz ve iletişim|Ana sayfa|Genel yasakları merkez ekibi inceler. Sunucu sahibi veya yetkili bir moderatör sizin adınıza itiraz edebilir. Yerel cezalar için sunucu sahibine başvurun.|Oyun UID’nizi, sunucu adını, ceza tarihini ve saatini, itiraz nedeninizi ve kanıtlarınızı hazırlayın.|İtiraz kanalları|İletişim bilgisi yok. Sunucu sahibine başvurun.|İletişim bilgileri yükleniyor…|İletişim bilgileri yüklenemedi.|Tekrar dene|Kapat|Girişe dön|İtiraz metni hazırla|Sunucu adı|Ceza tarihi, saati ve saat dilimi|İtiraz nedeni|Metni kopyalayıp kanıtları ekleyin ve yukarıdaki kanallardan biriyle gönderin. Taslak bu cihazda kalır. Kopyalamak itirazı göndermez.|İtirazı kopyala|Kopyala|Kopyalandı|Metne basılı tutun veya metni seçip elle kopyalayın.|İtiraz grubu|E-posta|Web sitesi|Diğer|Tüm alanları doldurun.|Aç',
vi:'Tiếng Việt|Khiếu nại và liên hệ|Trang chủ|Ban quản trị trung tâm xem xét lệnh cấm toàn hệ thống. Chủ máy chủ hoặc quản trị viên có thẩm quyền có thể khiếu nại thay bạn. Với hình phạt cục bộ, hãy liên hệ chủ máy chủ.|Chuẩn bị UID trong game, tên máy chủ, thời điểm bị phạt, lý do khiếu nại và bằng chứng.|Kênh khiếu nại|Chưa có thông tin liên hệ. Hãy liên hệ chủ máy chủ.|Đang tải thông tin…|Không thể tải thông tin liên hệ.|Thử lại|Đóng|Quay lại đăng nhập|Soạn đơn khiếu nại|Tên máy chủ|Ngày, giờ và múi giờ khi bị phạt|Lý do khiếu nại|Sao chép nội dung, đính kèm bằng chứng và gửi qua một kênh ở trên. Bản nháp chỉ ở trên thiết bị này. Thao tác sao chép không gửi đơn.|Sao chép đơn|Sao chép|Đã sao chép|Nhấn giữ hoặc chọn văn bản để sao chép thủ công.|Nhóm khiếu nại|Email|Trang web|Khác|Vui lòng điền đủ các trường.|Mở'
};
const byId = id => document.getElementById(id);
const params = new URLSearchParams(location.search);
const channelBox = byId('publicChannels');
const details = byId('publicAppeal');
const selector = byId('appealLanguage');
const form = byId('appealDraft');
const languages = Object.keys(messages);
function resolveLanguage(value) {
    const name = String(value || '').replace(/_/g,'-').toLowerCase();
    if (/^zh(-|$)/.test(name)) return /-(tw|mo|hk|hant)(-|$)/.test(name) ? 'zh-TW' : 'zh-CN';
    return languages.find(l => l === name.split('-')[0]);
}
let saved;
try { saved = localStorage.getItem('station.appeal.lang'); } catch {}
let language = [params.get('lang'),saved,...(navigator.languages || []),navigator.language]
    .map(resolveLanguage).find(Boolean) || 'en';
let t, profile, failed = false;
function element(tag, text) {
    const node = document.createElement(tag);
    node.textContent = text;
    return node;
}
function button(text, action) {
    const node = element('button', text);
    node.type = 'button';
    node.onclick = action;
    return node;
}
function hideResult(){
    const manual = byId('appealManual');
    if (manual) {manual.value = ''; manual.hidden = true;}
    if (byId('appealResult')) byId('appealResult').textContent = '';
}
async function copy(value, trigger) {
    const label = t;
    try {
        await navigator.clipboard.writeText(value);
        if (t !== label) return;
        const previous = trigger.textContent;
        trigger.disabled = true;
        trigger.textContent = t.copied;
        setTimeout(() => {if (t === label) trigger.textContent = previous;trigger.disabled = false;},1800);
    } catch {
        if (t !== label) return;
        const field = byId('appealManual');
        field.hidden = false;
        field.value = value;
        byId('appealResult').textContent = t.manual;
        field.focus();
        field.select();
        field.scrollIntoView({block:'nearest'});
    }
}
function contacts() {
    channelBox.replaceChildren();
    if (!profile) {
        channelBox.append(element('span',failed ? t.failure : t.loading));
        if (failed) channelBox.append(button(t.retry,load));
        return;
    }
    const labels = {'维权群':t.group, '邮箱':t.email, '微信':'WeChat', '网址':t.web, '其他':t.other};
    const lines = String(profile.appealContacts || '').split('\n');
    if (profile.supportEmail) lines.push('邮箱 '+profile.supportEmail);
    const seen = new Set();
    for (const line of lines) {
        const match = /^(维权群|微信|邮箱|网址|其他|QQ|Discord|Telegram)[\s:：]+(.+)$/i.exec(line.trim());
        const value = (match ? match[2] : line).trim();
        if (!value || seen.has(value)) continue;
        seen.add(value);
        const row = element('div','');
        row.className = 'contact-line';
        const caption = match ? labels[match[1]] || match[1] : t.other;
        const info = element('div','');
        info.append(element('small',caption),element('bdi',value));
        row.append(info);
        let href;
        if (/^https?:\/\//i.test(value)) {
            try { const url = new URL(value); if(!url.username && !url.password) href = url.href; } catch {}
        } else if (/^[^\s@?&#]+@[^\s@?&#]+\.[^\s@?&#]+$/.test(value)) href = 'mailto:'+value;
        if (href && !(details && params.get('client') === 'app')) {
            const link = element('a',t.open+' ↗');
            link.href=href; link.target='_blank'; link.rel='noreferrer noopener';
            row.append(link);
        }
        const action=button(t.copy,()=>copy(value,action));
        action.setAttribute('aria-label',t.copy+' · '+caption);
        row.append(action);
        channelBox.append(row);
    }
    if (!seen.size) channelBox.append(element('p',t.empty));
}
function render(){
    const values = messages[language].split('|');
    t = {};
    keys.forEach((key,i) => t[key]=values[i]);
    for (const link of document.querySelectorAll('[data-appeal-link]')) {
        link.textContent = language==='zh-CN'?'玩家申诉':t.title;
        link.lang=language;
    }
    if (!channelBox) return;
    (details || document.documentElement).lang=language;
    if (!details) document.title=t.title+' · Station 1147';
    if (byId('appealGuide')) byId('appealGuide').href='/appeal.html?from=login&lang='+language;
    document.querySelectorAll('[data-i18n]').forEach(node=>node.textContent=t[node.dataset.i18n]);
    selector.value=language;
    hideResult();
    contacts();
}
function setProfile(data) {
    profile=data;
    failed=false;
    if (form && profile.siteName) byId('appealSite').textContent=profile.siteName;
    contacts();
}
function unavailable() {failed=true;profile=null;contacts();}
async function load(){
    failed=false;
    contacts();
    const controller = new AbortController();
    const timeout=setTimeout(()=>controller.abort(),10000);
    try {
        const res=await fetch('/workspace/site-profile',{headers:{'X-Station-Workspace':'1'},credentials:'omit',signal:controller.signal});
        if (!res.ok) throw Error();
        setProfile(await res.json());
    } catch {unavailable();}
    finally {clearTimeout(timeout);}
}
if (!channelBox) {render(); return;}
window.StationAppeal={setProfile,unavailable,channels:()=>Array.from(channelBox.querySelectorAll('.contact-line'),line=>
    line.querySelector('small').textContent+' '+line.querySelector('bdi').textContent)};
for (const code of languages) selector.add(new Option(messages[code].split('|')[0],code));
selector.hidden=false;
selector.onchange=()=>{
    language=selector.value;
    try {localStorage.setItem('station.appeal.lang',language);} catch {}
    const url = new URL(location.href);
    url.searchParams.set('lang',language);
    history.replaceState(history.state,'',url);
    render();
};
if(details){
    const summary = details.querySelector('summary');
    if(params.get('appeal')==='1') details.open=true;
    function clearDeepLink(){
        const url=new URL(location.href);
        if(url.searchParams.has('appeal')) {
            url.searchParams.delete('appeal');
            history.replaceState(history.state,'',url);
        }
    }
    const close = () => {
        details.open = false;
        clearDeepLink();
        summary.focus();
        summary.scrollIntoView({block:'nearest'});
    };
    details.querySelectorAll('[data-appeal-close]').forEach(node=>node.onclick=close);
    details.addEventListener('toggle',()=>{if(!details.open){clearDeepLink();hideResult();}});
    details.addEventListener('keydown',e=>{if(e.key==='Escape' && details.open)close();});
} else {
    byId('appealBack').hidden=params.get('from')!=='login';
    form.addEventListener('input',hideResult);
    form.addEventListener('submit',event=>{
        event.preventDefault();
        hideResult();
        const fields=Array.from(form.querySelectorAll('[data-field]'));
        const missing=fields.find(node=>!node.value.trim());
        if(missing){byId('appealResult').textContent=t.required;missing.focus();return;}
        const draft=fields.map(node=>(t[node.dataset.field]||'UID')+' · '+node.value.trim()).join('\n');
        copy(draft,byId('copyDraft'));
    });
}
render();
if (!details) load();
})();
