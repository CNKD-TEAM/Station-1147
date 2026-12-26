// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

window.CAP_CUSTOM_WASM_URL = new URL('/vendor/cap/cap_wasm_bg.wasm',location.origin).href;
window.CAP_CUSTOM_HASHWX_URL = new URL('/vendor/cap/hashwx.wasm',location.origin).href;
window.CAP_PAKO_URL = new URL('/vendor/cap/pako_inflate.min.js',location.origin).href;
window.CAP_DISABLE_WIDGET_REF = true;
