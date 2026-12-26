// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

const sectionButtons = Array.from(document.querySelectorAll('[data-section-target]'));
const compactSections = Array.from(document.querySelectorAll('[data-compact-section]'));
function selectCompactSection(id) {
    for (const section of compactSections) section.toggleAttribute('data-inactive', section.id !== id);
    for (const button of sectionButtons) {
        if (button.dataset.sectionTarget === id) button.setAttribute('aria-current', 'page');
        else button.removeAttribute('aria-current');
    }
}
for (const button of sectionButtons) button.onclick = () => selectCompactSection(button.dataset.sectionTarget);
if (sectionButtons.length) selectCompactSection(sectionButtons[0].dataset.sectionTarget);

document.getElementById('token').addEventListener('keydown', event => {
    if (event.key === 'Enter') (document.getElementById('enter') || document.getElementById('login')).click();
});
