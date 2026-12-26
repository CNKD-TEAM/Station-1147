// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

const identityColors = [
    'FFFFFF DDDDDD AAAAAA 888888 666666 444444 000000',
    'FFB7DD FF88C2 FF44AA FF0088 C10066 A20055 8C0044',
    'FFCCCC FF8888 FF3333 FF0000 CC0000 AA0000 880000',
    'FFC8B4 FFA488 FF7744 FF5511 E63F00 C63300 A42D00',
    'FFDDAA FFBB66 FFAA33 FF8800 EE7700 CC6600 BB5500',
    'FFEE99 FFDD55 FFCC22 FFBB00 DDAA00 AA7700 886600',
    'FFFFBB FFFF77 FFFF33 FFFF00 EEEE00 BBBB00 888800',
    'EEFFBB DDFF77 CCFF33 BBFF00 99DD00 88AA00 668800',
    'CCFF99 BBFF66 99FF33 77FF00 66DD00 55AA00 227700',
    '99FF99 66FF66 33FF33 00FF00 00DD00 00AA00 008800',
    'BBFFEE 77FFCC 33FFAA 00FF99 00DD77 00AA55 008844',
    'AAFFEE 77FFEE 33FFDD 00FFCC 00DDAA 00AA88 008866',
    '99FFFF 66FFFF 33FFFF 00FFFF 00DDDD 00AAAA 008888',
    'CCEEFF 77DDFF 33CCFF 00BBFF 009FCC 0088A8 007799',
    'CCDDFF 99BBFF 5599FF 0066FF 0044BB 003C9D 003377',
    'CCCCFF 9999FF 5555FF 0000FF 0000CC 0000AA 000088',
    'CCBBFF 9F88FF 7744FF 5500FF 4400CC 2200AA 220088',
    'D1BBFF B088FF 9955FF 7700FF 5500DD 4400B3 3A0088',
    'E8CCFF D28EFF B94FFF 9900FF 7700BB 66009D 550088',
    'F0BBFF E38EFF E93EFF CC00FF A500CC 7A00A9 660088',
    'FFB3FF FF77FF FF3EFF FF00FF CC00CC 990099 770077'
].flatMap(row => row.split(' ').map(color => '#' + color));
const rainbowColors = ['#FF3333','#FF8800','#FFFF00','#33FF33','#33FFFF','#5599FF','#B94FFF'];
const titlePresets = [
    {id:'builtin-partner',name:'青黄 · 合作伙伴',colors:['#33FFFF','#FFFF00']},
    {id:'builtin-amber',name:'金橙 · 渐变',colors:['#FFDD55','#FF8800'],gradient:true},
    {id:'builtin-blue',name:'天蓝 · 渐变',colors:['#99FFFF','#0066FF'],gradient:true},
    {id:'builtin-violet',name:'粉紫 · 渐变',colors:['#FF88C2','#7700FF'],gradient:true},
    {id:'builtin-emerald',name:'青绿 · 渐变',colors:['#AAFFEE','#008844'],gradient:true},
    {id:'builtin-rainbow',name:'彩虹',colors:rainbowColors}
];
const glyphSegmenter = typeof Intl.Segmenter === 'function' ? new Intl.Segmenter('zh',{granularity:'grapheme'}) : null;
const idGlyphs = text => glyphSegmenter ? Array.from(glyphSegmenter.segment(text),g=>g.segment) : Array.from(text);
const idArray = value => typeof value==='string' ? JSON.parse(value) : (value||[]);

class TitleEditor {
    constructor(prefix) {
        this.field = document.getElementById(prefix+'Text');
        this.preview = document.getElementById(prefix+'Preview');
        this.color = document.getElementById(prefix+'Color');
        this.end = document.getElementById(prefix+'End');
        this.glyphs = [];
        this.nextColor = null;
        this.wholeStyle = null;
        this.field.addEventListener('input',()=>this.update());
    }
    update() {
        const next=idGlyphs(this.field.value);
        let prefix=0,suffix=0;
        while(prefix<this.glyphs.length&&prefix<next.length&&this.glyphs[prefix].text===next[prefix])prefix++;
        while(suffix<this.glyphs.length-prefix&&suffix<next.length-prefix&&
            this.glyphs[this.glyphs.length-1-suffix].text===next[next.length-1-suffix])suffix++;
        this.glyphs=[...this.glyphs.slice(0,prefix),...next.slice(prefix,next.length-suffix).map(text=>({text,color:this.nextColor})),
            ...this.glyphs.slice(this.glyphs.length-suffix)];
        if(this.wholeStyle){
            this.paint(this.wholeStyle.colors,this.wholeStyle.gradient,true);
            return;
        }
        this.render();
    }
    load(parts) {
        this.nextColor=null;
        this.wholeStyle=null;
        this.glyphs=idArray(parts).flatMap(piece=>idGlyphs(piece.text).map(text=>({text,color:piece.color})));
        this.field.value=this.glyphs.map(glyph=>glyph.text).join('');
        this.field.setSelectionRange(0,0);
        this.render();
    }
    parts() {
        const result=[];
        for(const glyph of this.glyphs){
            const last=result.at(-1);
            if(last?.color===glyph.color)last.text+=glyph.text;
            else result.push({...glyph});
        }
        return result;
    }
    paint(colors,gradient=false,whole=false) {
        if(colors.some(c=>!/^#[0-9A-F]{6}$/i.test(c)))throw Error('请输入 #RRGGBB 颜色');
        const from=this.field.selectionStart,to=this.field.selectionEnd;
        whole=whole||from===to||(from===0&&to===this.field.value.length);
        this.wholeStyle=whole?{colors,gradient}:null;
        let index=0;
        const selected=this.glyphs.filter(glyph=>{
            const start=index;index+=glyph.text.length;
            return whole||(start<to&&index>from);
        });
        this.nextColor=colors[0].toUpperCase();
        this.tint(selected,colors,gradient);
        this.render();
    }
    tint(selected,colors,gradient){
        const rgb=c=>[1,3,5].map(i=>parseInt(c.slice(i,i+2),16));
        const first=rgb(colors[0]),last=rgb(colors.at(-1));
        selected.forEach((glyph,i)=>{
            glyph.color=gradient
                ? '#'+first.map((x,j)=>Math.round(x+(last[j]-x)*i/Math.max(1,selected.length-1)).toString(16).padStart(2,'0')).join('')
                : colors[i%colors.length];
            glyph.color=glyph.color.toUpperCase();
        });
    }
    render() {
        let parts=this.parts();
        this.preview.dataset.kind=parts.length?'title':'empty';
        if(!parts.length&&this.wholeStyle){
            parts=idGlyphs('头衔预览示例').map(text=>({text}));
            this.tint(parts,this.wholeStyle.colors,this.wholeStyle.gradient);
            this.preview.dataset.kind='sample';
        }else if(!parts.length&&idArray(this.fallback).length){
            parts=idArray(this.fallback);
            this.preview.dataset.kind='group';
        }
        const pieces=parts.map(piece=>{
            const span=document.createElement('span');
            if(piece.color)span.style.color=piece.color;
            span.textContent=piece.text;return span;
        });
        this.preview.replaceChildren(...(pieces.length?pieces:[document.createTextNode('输入文字后预览')]));
    }
}

