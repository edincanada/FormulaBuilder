/*
 * Copyright 2026 Ed Arvelaez
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

"use strict";

document.documentElement.classList.add("js");

const tabGroups = Array.from(document.querySelectorAll("[data-example-tabs]"));
function selectTab(group, language, focus = false) {
    for (const tab of group.querySelectorAll("[data-tab]")) {
        const selected = tab.dataset.tab === language;
        tab.setAttribute("aria-selected", String(selected));
        tab.tabIndex = selected ? 0 : -1;
        if (selected && focus) tab.focus();
    }
    for (const panel of group.querySelectorAll("[data-panel]")) panel.hidden = panel.dataset.panel !== language;
}

for (const group of tabGroups) {
    group.querySelector(".format-tabs").setAttribute("role", "tablist");
    const tabs = Array.from(group.querySelectorAll("[data-tab]"));
    const panels = Array.from(group.querySelectorAll("[data-panel]"));
    tabs.forEach((tab, index) => {
        tab.setAttribute("role", "tab");
        tab.setAttribute("aria-controls", panels[index].id);
        panels[index].setAttribute("role", "tabpanel");
        panels[index].setAttribute("aria-labelledby", tab.id);
        tab.addEventListener("click", () => selectTab(group, tab.dataset.tab));
        tab.addEventListener("keydown", event => {
            let next;
            if (event.key === "ArrowRight") next = (index + 1) % tabs.length;
            if (event.key === "ArrowLeft") next = (index + tabs.length - 1) % tabs.length;
            if (event.key === "Home") next = 0;
            if (event.key === "End") next = tabs.length - 1;
            if (next === undefined) return;
            event.preventDefault();
            selectTab(group, tabs[next].dataset.tab, true);
        });
    });
    selectTab(group, "csharp");
}

const search = document.querySelector("#operation-search");
const namespace = document.querySelector("#namespace-filter");
const cards = Array.from(document.querySelectorAll("[data-operation]"));
const operationGroups = Array.from(document.querySelectorAll("[data-operation-group]"));
const results = document.querySelector("#operation-results");
function filterOperations() {
    const terms = search.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
    let visible = 0;
    const names = new Set();
    for (const card of cards) {
        const matches = (namespace.value === "all" || namespace.value === card.dataset.category)
            && terms.every(term => card.dataset.search.toLowerCase().includes(term));
        card.hidden = !matches;
        if (matches) { visible++; names.add(card.dataset.operation); }
    }
    for (const group of operationGroups) group.hidden = !Array.from(group.querySelectorAll("[data-operation]")).some(card => !card.hidden);
    results.textContent = `${visible} of ${cards.length} examples · ${names.size} operations`;
    document.querySelector("#no-results").hidden = visible !== 0;
    if (visible === 1 && terms.length > 0) cards.find(card => !card.hidden).open = true;
}
search.addEventListener("input", filterOperations);
namespace.addEventListener("change", filterOperations);
document.querySelector("#preferred-language").addEventListener("change", event => {
    for (const group of tabGroups) selectTab(group, event.target.value);
});
document.querySelector("[data-expand]").addEventListener("click", () => { for (const card of cards) if (!card.hidden) card.open = true; });
document.querySelector("[data-collapse]").addEventListener("click", () => { for (const card of cards) if (!card.hidden) card.open = false; });
document.querySelector("[data-reset]").addEventListener("click", () => {
    search.value = "";
    namespace.value = "all";
    filterOperations();
    search.focus();
});
filterOperations();

for (const button of document.querySelectorAll("[data-copy]")) {
    button.addEventListener("click", async () => {
        const code = button.closest(".code-block").querySelector("code");
        let copied = false;
        try {
            if (navigator.clipboard && navigator.clipboard.writeText) {
                await navigator.clipboard.writeText(code.textContent);
                copied = true;
            }
        } catch { /* Local file pages can restrict clipboard access; select text below. */ }
        if (!copied) {
            const range = document.createRange();
            range.selectNodeContents(code);
            const selection = window.getSelection();
            selection.removeAllRanges();
            selection.addRange(range);
        }
        button.textContent = copied ? "Copied" : "Selected";
        document.querySelector("#copy-status").textContent = copied ? "Code copied to clipboard." : "Code selected. Press Control+C or Command+C to copy.";
        setTimeout(() => { button.textContent = "Copy"; }, 1800);
    });
}
for (const button of document.querySelectorAll("[data-download]")) {
    button.addEventListener("click", () => {
        const block = button.closest(".code-block");
        const blob = new Blob([block.querySelector("code").textContent + "\n"], { type: "text/plain;charset=utf-8" });
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = block.dataset.filename;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
}

function revealHash() {
    if (!location.hash) return;
    let target;
    try { target = document.getElementById(decodeURIComponent(location.hash.slice(1))); } catch { return; }
    if (!target) return;
    if (target.closest("[data-operation-group]")) {
        search.value = "";
        namespace.value = "all";
        filterOperations();
    }
    const details = target.closest("details");
    if (details) details.open = true;
    if (target.matches("[data-panel]")) selectTab(target.closest("[data-example-tabs]"), target.dataset.panel);
    requestAnimationFrame(() => target.scrollIntoView({ block: "start" }));
}
window.addEventListener("hashchange", revealHash);
revealHash();

let printState = [];
window.addEventListener("beforeprint", () => {
    printState = Array.from(document.querySelectorAll("details"), details => [details, details.open]);
    for (const [details] of printState) details.open = true;
});
window.addEventListener("afterprint", () => { for (const [details, open] of printState) details.open = open; });
document.querySelector("[data-print]").addEventListener("click", () => window.print());

if ("IntersectionObserver" in window) {
    const links = Array.from(document.querySelectorAll(".primary-nav > a"));
    const observer = new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            for (const link of links) link.classList.toggle("active", link.hash === "#" + entry.target.id);
        }
    }, { rootMargin: "-10% 0px -70% 0px" });
    for (const section of document.querySelectorAll("main > .guide-section")) observer.observe(section);
}
