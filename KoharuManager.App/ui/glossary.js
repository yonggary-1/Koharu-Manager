// Koharu Manager의 용어집 만들기. 원문에서 고유명사를 뽑아 번역어를 정하고, 규칙으로 거르고, 검수하고, 합친 용어를 조각으로 나눈다.
// Copyright (C) 2026 yonggary-1. SPDX-License-Identifier: GPL-3.0-only
// 언어 판단만 모델에 묻고 나머지는 모두 프로그램이 한다. 화면(DOM)과 C#을 모르며, 모델에 묻는 일은 ask로 받는다(node에서도 돈다).
// 한국 한자음 표(GLM_HANJA)는 hanja-ko.js에 있다.
'use strict';
(() => {
// ───────── 소리 견주기 ─────────
// 닿소리: K T P C(예사) KH TH PH CH(거센) S H N M R, F(フ), G(받침 ㅇ), Q(ッ). 홀소리는 소문자.
const CHO = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
const CHO_CLS = { "ㄱ": "K", "ㄲ": "K", "ㅋ": "KH", "ㄷ": "T", "ㄸ": "T", "ㅌ": "TH", "ㅂ": "P", "ㅃ": "P", "ㅍ": "PH", "ㅅ": "S", "ㅆ": "S", "ㅈ": "C", "ㅉ": "C", "ㅊ": "CH", "ㅎ": "H", "ㄴ": "N", "ㅁ": "M", "ㄹ": "R", "ㅇ": "" };
const JUNG = ["a", "e", "ya", "ye", "eo", "e", "yeo", "ye", "o", "wa", "we", "we", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i"];
const JONG = ["", "K", "K", "K", "N", "N", "N", "T", "R", "K", "M", "R", "R", "R", "P", "R", "M", "P", "P", "S", "S", "G", "T", "T", "K", "T", "P", "T"];
const UNY = { ya: "a", yu: "u", yo: "o", ye: "e", yeo: "eo" };
const base = (x) => (x.length === 2 && x[1] === "H" ? x[0] : x);
const is_c = (x) => x === "C" || x === "CH";

function ko_phones(s) {
  const out = [];
  for (const ch of String(s)) {
    const c = ch.charCodeAt(0) - 0xac00;
    if (c < 0 || c > 11171) continue;
    const cho = CHO_CLS[CHO[Math.floor(c / 588)]];
    let v = JUNG[Math.floor((c % 588) / 28)];
    const jong = JONG[c % 28];
    // ㄹ받침 + ㄹ(릴리 = リリ)은 ㄹ 하나로
    if (cho && !(cho === "R" && out[out.length - 1] === "R")) out.push(cho);
    if (is_c(cho) && UNY[v]) v = UNY[v]; // 챠 = 차
    out.push(v);
    if (jong) out.push(jong);
  }
  return out;
}

const KANA_ROWS = {
  "": "アイウエオ", KH: "カキクケコ", K: "ガギグゲゴ", S: "サシスセソ", C: "ザジズゼゾ",
  TH: "タ__テト", T: "ダ__デド", N: "ナニヌネノ", H: "ハヒ_ヘホ", P: "バビブベボ", PH: "パピプペポ", M: "マミムメモ", R: "ラリルレロ"
};
const VOW5 = ["a", "i", "u", "e", "o"];
const KANA = new Map();
for (const [c, row] of Object.entries(KANA_ROWS)) [...row].forEach((k, i) => { if (k !== "_") KANA.set(k, [c, VOW5[i]]); });
const K_EXTRA = { "チ": ["CH", "i"], "ヂ": ["C", "i"], "ツ": ["CH", "eu"], "ヅ": ["C", "eu"], "ス": ["S", "eu"], "ズ": ["C", "eu"], "フ": ["F", "u"], "ヤ": ["", "ya"], "ユ": ["", "yu"], "ヨ": ["", "yo"], "ワ": ["", "wa"], "ヲ": ["", "o"], "ヴ": ["P", "u"], "ヵ": ["KH", "a"], "ヶ": ["K", "e"], "ヰ": ["", "i"], "ヱ": ["", "e"] };
for (const [k, v] of Object.entries(K_EXTRA)) KANA.set(k, v);
const SMALL_Y = { "ャ": "ya", "ュ": "yu", "ョ": "yo" };
const SMALL_V = { "ァ": "a", "ィ": "i", "ゥ": "u", "ェ": "e", "ォ": "o", "ヮ": "a" };
const W_GLIDE = { a: "wa", i: "wi", e: "we", o: "wo", u: "u" };

function to_kata(s) {
  return String(s).replace(/[ぁ-ゖ]/g, (h) => String.fromCharCode(h.charCodeAt(0) + 0x60));
}

/** 가나 글자열 → 소리 조각. 가나가 아닌 글자를 만나면 null. */
function kana_phones(s) {
  const t = [...to_kata(s)];
  const out = [];
  for (let i = 0; i < t.length; i++) {
    const k = t[i];
    if (k === "ー" || k === "・" || k === "＝" || k === "=" || k === " " || k === "　" || k === "〜" || k === "～") continue;
    if (k === "ッ") { out.push("Q"); continue; }
    if (k === "ン") { out.push("N"); continue; }
    let b = KANA.get(k);
    if (!b && SMALL_V[k]) b = ["", SMALL_V[k]];
    if (!b && SMALL_Y[k]) b = ["", SMALL_Y[k]];
    if (!b) return null;
    let [c, v] = b;
    const nx = t[i + 1];
    if (nx && SMALL_Y[nx]) {
      v = SMALL_Y[nx];
      i++;
    } else if (nx && SMALL_V[nx]) {
      const sv = SMALL_V[nx];
      if (k === "ウ" || k === "ク" || k === "グ") v = W_GLIDE[sv] ?? sv; // ウィ, クァ
      else if (v === "i" && sv === "e") v = "ye"; // シェ, ジェ, チェ
      else v = sv; // ティ, ファ, ヴァ, ツァ
      i++;
    }
    if (is_c(c) && UNY[v]) v = UNY[v];
    if (c) out.push(c);
    out.push(v);
  }
  return out;
}


// ── 한자 → 한국 한자음 ───────────────────────────────
const DUEUM = { "라": "나", "래": "내", "로": "노", "뢰": "뇌", "루": "누", "르": "느", "랑": "낭", "랭": "냉", "록": "녹", "론": "논", "롱": "농", "릉": "능", "락": "낙", "란": "난", "람": "남", "랍": "납", "략": "약", "량": "양", "려": "여", "력": "역", "련": "연", "렬": "열", "렴": "염", "렵": "엽", "령": "영", "례": "예", "료": "요", "룡": "용", "류": "유", "륙": "육", "륜": "윤", "률": "율", "륭": "융", "리": "이", "린": "인", "림": "임", "립": "입", "녀": "여", "뇨": "요", "뉴": "유", "니": "이", "닉": "익", "닐": "일", "님": "임", "년": "연", "념": "염", "녕": "영" };
const RE_HAN1 = /[㐀-鿿豈-﫿々]/;

/** 한자(와 々)만으로 된 낱말 → 한국 한자음 후보(많아야 max개). 모르는 글자가 있으면 []. */
function hanja_readings(s, max = 24) {
  const H = globalThis.GLM_HANJA || {};
  let combos = [""];
  let prev = null;
  for (const ch of String(s)) {
    if (ch === "・" || ch === " " || ch === "　") { combos = combos.map((x) => x + " "); continue; }
    const key = ch === "々" ? prev : ch;
    const rd = key && H[key];
    if (!rd) return [];
    prev = key;
    const opts = [...rd].slice(0, 3);
    const next = [];
    for (const a of combos) for (const b of opts) if (next.length < max) next.push(a + b);
    combos = next;
  }
  const out = new Set();
  for (const c of combos) {
    out.add(c);
    const f = c[0];
    if (DUEUM[f]) out.add(DUEUM[f] + c.slice(1));
  }
  return [...out];
}

// 섞인 낱말 뒤 높임말(さん → 씨 등)은 따로 붙여 본다
const HONOR = [["さん", "씨"], ["さま", "님"], ["様", "님"], ["ちゃん", "짱"], ["くん", "군"], ["君", "군"], ["殿", "공"], ["先輩", "선배"], ["先生", "선생"]];

/** 한자·가나가 섞인 낱말 → 소리 조각 후보들(한자 덩이는 한자음, 가나 덩이는 가나 소리). */
function mixed_targets(s, max = 4) {
  let core = String(s).replace(/[・\s＝=]/g, "");
  let tail = [];
  for (const [jp, ko] of HONOR) if (core.length > jp.length && core.endsWith(jp)) { core = core.slice(0, -jp.length); tail = ko_phones(ko); break; }
  const segs = core.match(/[㐀-鿿豈-﫿々]+|[ぁ-ゖァ-ヺー]+|./g) ?? [];
  let combos = [[]];
  for (const seg of segs) {
    let opts;
    if (RE_HAN1.test(seg[0])) opts = hanja_readings(seg, 4).map((r) => ko_phones(r));
    else {
      const k = kana_phones(seg);
      opts = k ? [k] : [];
    }
    if (!opts.length) return [];
    const next = [];
    for (const a of combos) for (const b of opts) if (next.length < max) next.push([...a, ...b]);
    combos = next;
  }
  return combos.map((c) => [...c, ...tail]).filter((c) => c.length >= 2);
}


// ── 소리 거리 ────────────────────────────────────────
const VOW = new Set(["a", "e", "i", "o", "u", "eo", "eu", "ya", "ye", "yo", "yu", "yeo", "wa", "we", "wi", "wo", "ui"]);
const PAIR = new Map();
function pair(a, b, c) { PAIR.set(a + "|" + b, c); PAIR.set(b + "|" + a, c); }
// 닿소리(예사·거센은 base로 같게 본 뒤 0.15)
pair("S", "C", 0.5); pair("T", "C", 0.5); pair("H", "P", 0.5); pair("F", "P", 0.15); pair("F", "H", 0.15);
pair("N", "M", 0.5); pair("N", "G", 0.4); pair("M", "G", 0.5); pair("R", "N", 0.6); pair("K", "G", 0.7);
pair("Q", "S", 0.25); pair("Q", "K", 0.35); pair("Q", "T", 0.35); pair("Q", "P", 0.35); pair("S", "T", 0.8); pair("K", "H", 0.8);
// 홀소리
pair("a", "eo", 0.45); pair("a", "e", 0.35); pair("eo", "o", 0.5); pair("u", "eu", 0.25); pair("o", "eu", 0.4); pair("o", "u", 0.6);
pair("e", "i", 0.7); pair("i", "ui", 0.3); pair("eu", "i", 0.6); pair("e", "ye", 0.3); pair("a", "ya", 0.3); pair("o", "yo", 0.3);
pair("u", "yu", 0.3); pair("eo", "yeo", 0.3); pair("yo", "yeo", 0.4); pair("wa", "a", 0.4); pair("wa", "wo", 0.5); pair("wo", "o", 0.4);
pair("wo", "eo", 0.5); pair("wi", "i", 0.4); pair("we", "e", 0.4); pair("e", "eo", 0.7); pair("eu", "eo", 0.6); pair("ya", "e", 0.5);

function sub_cost(a, b) {
  if (a === b) return 0;
  const va = VOW.has(a), vb = VOW.has(b);
  if (va !== vb) return 1.6;
  if (va) return PAIR.get(a + "|" + b) ?? 1;
  const ba = base(a), bb = base(b);
  if (ba === bb) return 0.15;
  return PAIR.get(ba + "|" + bb) ?? 1;
}
function indel_cost(a) {
  if (a === "u" || a === "eu") return 0.35; // 일본어 덧붙은 우(ク, ス)
  if (a === "Q") return 0.3; // ッ
  if (a === "i") return 0.6;
  if (a === "N" || a === "G") return 0.6;
  if (a === "R") return 0.7;
  return 1;
}

// 소리 조각을 번호로 바꿔 비용 표를 미리 만든다.
const PHONES = ["K", "T", "P", "C", "KH", "TH", "PH", "CH", "S", "H", "N", "M", "R", "F", "G", "Q", ...VOW];
const CODE = new Map(PHONES.map((p, i) => [p, i]));
const NP = PHONES.length;
const SUB = new Float64Array(NP * NP);
const INDEL = new Float64Array(NP);
for (let i = 0; i < NP; i++) {
  INDEL[i] = indel_cost(PHONES[i]);
  for (let j = 0; j < NP; j++) SUB[i * NP + j] = sub_cost(PHONES[i], PHONES[j]);
}
const enc = (ph) => Uint8Array.from(ph, (p) => CODE.get(p) ?? 0);
let ROW_A = new Float64Array(64), ROW_B = new Float64Array(64);

/** 번호로 바꾼 두 소리 조각 줄의 닮음(0~1). floor 밑이면 일찍 그만두고 0. */
function enc_sim(a, b, floor = 0) {
  const n = a.length, m = b.length;
  if (!n || !m) return 0;
  if (ROW_A.length <= m) { ROW_A = new Float64Array(m * 2 + 1); ROW_B = new Float64Array(m * 2 + 1); }
  const L = n > m ? n : m;
  const max_cost = (1 - floor) * L;
  let prev = ROW_A, cur = ROW_B;
  prev[0] = 0;
  for (let j = 1; j <= m; j++) prev[j] = prev[j - 1] + INDEL[b[j - 1]];
  for (let i = 1; i <= n; i++) {
    const ai = a[i - 1], da = INDEL[ai], row = ai * NP;
    cur[0] = prev[0] + da;
    let lo = cur[0];
    for (let j = 1; j <= m; j++) {
      const bj = b[j - 1];
      let v = prev[j] + da;
      const x = cur[j - 1] + INDEL[bj];
      if (x < v) v = x;
      const y = prev[j - 1] + SUB[row + bj];
      if (y < v) v = y;
      cur[j] = v;
      if (v < lo) lo = v;
    }
    if (floor && lo > max_cost) return 0;
    const t = prev; prev = cur; cur = t;
  }
  const r = 1 - prev[m] / L;
  return r > 0 ? r : 0;
}

/** 두 소리 조각 줄의 닮음(0~1). */
function phone_sim(a, b, floor = 0) {
  return enc_sim(enc(a), enc(b), floor);
}

// ───────── 용어 거르기·검수·나누기 ─────────
// 모델 답에서 줄마다 JSON 객체를 꺼낸다. 깨진 줄은 버린다.
function gl_parse_objects(text) {
  const out = [];
  for (const line of String(text ?? "").split("\n")) {
    const a = line.indexOf("{");
    const b = line.lastIndexOf("}");
    if (a < 0 || b <= a) continue;
    try {
      const v = JSON.parse(line.slice(a, b + 1));
      if (v && typeof v === "object" && !Array.isArray(v)) out.push(v);
    } catch {}
  }
  return out;
}

// 원문 한 덩이에서 고유명사를 뽑게 하는 지시문.
function gl_glossary_prompt(src_lang, dst_lang, block) {
  return [
    `다음은 ${src_lang} 만화 대사를 OCR로 읽은 원문의 일부다. 한 줄이 말풍선 하나다.`,
    `여기서 고유명사만 뽑아 ${dst_lang} 번역어를 정하라.`,
    "- 뽑을 것: 인물 이름과 별명, 지명, 나라·조직·가문 이름, 기술·마법·아이템 이름, 이 작품에만 나오는 용어",
    "- 뽑지 말 것: 일반 명사, 흔한 단어, 직함만 있는 말, 효과음·의성어·의태어, 문장, 숫자",
    `- 번역어는 자연스러운 ${dst_lang} 표기로 정한다.`,
    "- 원문에서 이름 뒤 괄호에 읽는 법(후리가나)이 있으면 그 읽기를 따른다. 읽기가 확실하지 않은 한자 이름은 가장 흔한 읽기로 하고 info에 '읽기 추정'이라고 적는다.",
    "- src는 원문에 나온 글자 그대로 쓴다. 원문에 없는 것을 만들지 마라.",
    "- src는 낱말 하나 전체로 뽑는다. 다른 낱말이나 활용형의 일부(聞いたこと의 いたこ 같은 것)를 뽑지 마라.",
    `- dst는 ${dst_lang} 글자로만 쓴다. 원문 한자·가나를 남기지 말고, 괄호로 원문이나 뜻풀이를 덧붙이지 마라(뜻풀이는 info에).`,
    '- 한 줄에 하나씩 JSON만 출력한다: {"src":"원문 표기","dst":"번역어","type":"인물|지명|조직|기술|아이템|용어","info":"짧은 설명(인물이면 성별)"}',
    "- 고유명사가 없으면 아무것도 출력하지 마라. 설명 글은 쓰지 마라.",
    "",
    "원문:",
    block
  ].join("\n");
}

// 한국어 번역어 정리: 괄호 설명을 떼고 한자·가나가 없는 쪽을 고른다. 쓸 수 없으면 null. 원문에도 괄호가 있으면 그대로 둔다.
function gl_gloss_clean_dst(src, dst) {
  const bad = (s) => !s.trim() || gl_han(s) > 0 || gl_kana(s) > 0;
  const paren = /[(（][^()（）]*[)）]/g;
  if (!/[(（]/.test(dst) || /[(（]/.test(src)) return bad(dst) ? null : dst;
  const outer = dst.replace(paren, "").replace(/\s{2,}/g, " ").trim();
  if (!bad(outer)) return outer;
  const inner = (dst.match(paren) ?? []).map((x) => x.slice(1, -1).trim()).find((x) => !bad(x));
  return inner ?? null;
}

// 한글 번역어에 원문에 없는 로마자가 섞였는가(홋카ido). 숫자 뒤 단위(88mm)와 따로 선 로마 숫자(심도 II)는 괜찮다.
function gl_latin_mix(src, dst) {
  const d = String(dst ?? "");
  const s = String(src ?? "");
  if (!/[가-힣]/.test(d) || /[A-Za-zＡ-Ｚａ-ｚ]/.test(s)) return false;
  // 로마 숫자: 원문에 Ⅰ~Ⅻ가 있으면 한글에 붙어도(심도II) 괜찮고, 없으면 따로 선 것만
  const roman = /[Ⅰ-ↈ]/.test(s) ? /(?<![A-Za-z])[IVX]+(?![A-Za-z])/g : /(?<![A-Za-z가-힣])[IVX]+(?![A-Za-z가-힣])/g;
  return /[A-Za-z]/.test(d.replace(/\d\s*[A-Za-z]{1,3}(?![A-Za-z])/g, "").replace(roman, ""));
}

// 짧은 히라가나 낱말이 대개 한자 바로 뒤에 나오면 다른 낱말의 일부로 본다(いたこ ← 聞いたこと).
function gl_inside_word(haystack, src) {
  if (!/^[ぁ-ゖー]{1,4}$/.test(src)) return false;
  let all = 0, after_han = 0;
  for (const h of haystack) for (let i = h.indexOf(src); i >= 0; i = h.indexOf(src, i + 1)) {
    all++;
    if (GL_HAN_CH.test(h[i - 1] ?? "")) after_han++;
  }
  return all > 0 && after_han >= all * 0.4;
}

const GL_KATA_WORD_RE = /[ァ-ヺｦ-ﾝ][ァ-ヺｦ-ﾝー・]*/g;

// 이름 뒤에서 떼어 보는 조사. 이름 끝과 헷갈리는 한 글자(아·야·여·와·이·가·나)는 넣지 않는다.
const GL_PARTICLES = ["이라는", "에게서", "께서는", "에게는", "한테서", "에서는", "으로는", "이라고", "까지", "부터", "에게", "께서", "한테", "에서", "으로", "처럼", "보다", "라는", "라고", "님의", "님은", "님이", "님을", "씨의", "씨는", "씨가", "씨를", "은", "는", "을", "를", "의", "과", "도", "로", "만", "에", "님", "씨"];

const GL_CHO = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";

// 가나 첫 글자마다 한글로 적을 때 올 수 있는 첫소리.
const GL_KANA_ROWS = [
  ["アイウエオァィゥェォヤユヨャュョワヲヰヱ", "ㅇ"], ["カキクケコヵヶ", "ㅋㄱㄲ"], ["ガギグゲゴ", "ㄱㄲ"], ["サスセソ", "ㅅㅆ"], ["シ", "ㅅㅆ"],
  ["ザズゼゾジ", "ㅈㅉ"], ["タテト", "ㅌㄷㄸ"], ["チ", "ㅊㅈㅉ"], ["ツ", "ㅊㅆㅉㅌ"], ["ダデド", "ㄷㄸ"], ["ヂヅ", "ㅈ"],
  ["ナニヌネノ", "ㄴ"], ["ハヒヘホ", "ㅎ"], ["フ", "ㅍㅎ"], ["バビブベボヴ", "ㅂㅃ"], ["パピプペポ", "ㅍㅂㅃ"], ["マミムメモ", "ㅁ"], ["ラリルレロ", "ㄹㄴ"]
];

function gl_initial_ok(term, word) {
  const k = String(term).replace(/^[・ー]+/, "")[0];
  const h = String(word).charCodeAt(0) - 0xac00;
  if (!k || h < 0 || h > 11171) return false;
  const row = GL_KANA_ROWS.find(([ks]) => ks.includes(k));
  return row ? row[1].includes(GL_CHO[Math.floor(h / 588)]) : true;
}

// 번역어 뒤에 붙어도 되는 말.
const GL_UNIFY_SUFFIX = new Set([...GL_PARTICLES, "이", "가", "와", "야", "아", "여", "나", "랑", "이랑", "하고", "이나", "이고", "이며", "이다", "인", "이여", "께", "님께", "로서", "으로서", "에게로",
  "가문", "가문의", "가문은", "가문이", "가문을", "가문에", "가문과", "가문에서", "가의", "가에", "공", "공의", "공은", "공이", "공을", "공께서", "경", "경의", "경은", "양", "양의", "양은", "군", "왕", "왕의", "왕은", "왕이", "왕을"]);

// 한글을 자모로 푼다.
function gl_jamo(s) {
  const out = [];
  for (const ch of String(s)) {
    const h = ch.charCodeAt(0) - 0xac00;
    if (h < 0 || h > 11171) {
      out.push(ch);
      continue;
    }
    out.push(`c${Math.floor(h / 588)}`, `v${Math.floor(h % 588 / 28)}`);
    if (h % 28) out.push(`t${h % 28}`);
  }
  return out;
}

// 두 자모 줄의 편집 거리.
function gl_edit(a, b) {
  const d = Array.from({ length: a.length + 1 }, (_, i) => [i, ...Array(b.length).fill(0)]);
  for (let j = 1; j <= b.length; j++) d[0][j] = j;
  for (let i = 1; i <= a.length; i++) for (let j = 1; j <= b.length; j++) d[i][j] = Math.min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
  return d[a.length][b.length];
}

// 이름 표기라면 끝에 오지 않을 말(조사·활용 어미).
const GL_UNIFY_BAD_END = ["을", "를", "은", "는", "의", "에게", "에서", "으로", "하고", "하게", "하는", "한", "했", "해", "된", "되", "적인", "했다", "했던", "하던", "한다", "하다", "됐다", "였다", "였던", "있다", "없다"];

function gl_has_target_script(dst, dst_code) {
  if (String(dst_code).toUpperCase() !== "KO") return true;
  return /[가-힣]/.test(dst);
}

// 앞뒤 괄호와 공백을 뗀 말.
function gl_bare(s) {
  return String(s ?? "").trim().replace(/^[【「『\[〔《〈]+|[】」』\]〕》〉]+$/g, "").trim();
}

const GL_KATA_CH = /[ァ-ヺー]/;

const GL_HAN_CH = /[㐀-鿿]/;

// 견주기용: 전각·반각을 같게 하고 공백을 뺀다.
function gl_nos(s) {
  return String(s ?? "").normalize("NFKC").replace(/\s/g, "");
}

// 앞뒤 괄호를 뗀 말. 한쪽 괄호만 벗겨지면 벗기지 않는다.
function gl_gbare(s) {
  const o = String(s ?? "").trim();
  const r = o.replace(/^[【「『\[〔《〈]+|[】」』\]〕》〉]+$/g, "").trim();
  const pairs = [["『", "』"], ["「", "」"], ["《", "》"], ["【", "】"], ["〔", "〕"], ["〈", "〉"], ["[", "]"]];
  const bal = (x) => pairs.every(([a, b]) => x.split(a).length === x.split(b).length);
  return bal(r) || !bal(o) ? r : o;
}

// 글자마다 붙인 강조점.
const GL_EMPH_RE = /[（(]\s*[・·•‧∙･]\s*[）)]/g;

function gl_unemph(s) {
  return String(s ?? "").replace(GL_EMPH_RE, "");
}

// 견주기용: 강조점·가운뎃점·공백을 뺀 모양.
function gl_gtext(s) {
  return gl_nos(gl_unemph(s)).replace(/[・·•‧∙･]/g, "");
}

// 용어로 세지 않을 관용구(サマになる).
const GL_TERM_IDIOMS = [["サマ", /^にな/]];

// 원문에 용어가 더 긴 낱말의 일부가 아니게 나오는 수(ハイライト의 ライト, 英雄譚의 英雄, 立ち位置의 位置는 세지 않음).
function gl_term_hits(src, term) {
  const reading = /^[ぁ-ゖァ-ヺー]+$/.test(term);
  let n = 0;
  for (let i = src.indexOf(term); i >= 0; i = src.indexOf(term, i + 1)) {
    const a = src[i - 1] ?? "";
    const b = src[i + term.length] ?? "";
    if (reading && (a === "（" || a === "(") && (b === "）" || b === ")") && GL_HAN_CH.test(src[i - 2] ?? "")) continue;
    if (GL_KATA_CH.test(a) || GL_KATA_CH.test(b)) continue;
    if ((GL_HAN_CH.test(term[0]) && GL_HAN_CH.test(a)) || (GL_HAN_CH.test(term.at(-1)) && GL_HAN_CH.test(b))) continue;
    // 한자 + 동사 활용 가나 한 글자 + 용어(`立ち位置`, `折り紙人形`)는 한 낱말이다
    // の·に·い 같은 글자는 넣지 않는다(`彼の位置`, `高い位置`는 따로 쓰인 낱말이다).
    if (GL_HAN_CH.test(term[0]) && /[ちきりみびぎ]/.test(a) && GL_HAN_CH.test(src[i - 2] ?? "")) continue;
    // 관용구 안의 용어는 세지 않는다
    if (GL_TERM_IDIOMS.some(([t, re]) => t === term && re.test(src.slice(i + term.length)))) continue;
    n++;
  }
  return n;
}

// 낫표 네 가지의 수.
function gl_brackets(s) {
  const t = String(s);
  return ["「", "」", "『", "』"].map((c) => t.split(c).length - 1).join(",");
}

// 가나 수.
function gl_kana(s) {
  return (String(s).match(/[぀-ヿ]/g) ?? []).length;
}

// 한자 수.
function gl_han(s) {
  return (String(s).match(/[㐀-鿿]/g) ?? []).length;
}

// 한글에 붙어 남은 짧은 가나 조각(알웨ン)을 소리대로 한글로 옮기는 표.
const GL_KATA_HANGUL = {
  ア: "아", イ: "이", ウ: "우", エ: "에", オ: "오", カ: "카", キ: "키", ク: "쿠", ケ: "케", コ: "코", サ: "사", シ: "시", ス: "스", セ: "세", ソ: "소",
  タ: "타", チ: "치", ツ: "츠", テ: "테", ト: "토", ナ: "나", ニ: "니", ヌ: "누", ネ: "네", ノ: "노", ハ: "하", ヒ: "히", フ: "후", ヘ: "헤", ホ: "호",
  マ: "마", ミ: "미", ム: "무", メ: "메", モ: "모", ヤ: "야", ユ: "유", ヨ: "요", ラ: "라", リ: "리", ル: "루", レ: "레", ロ: "로", ワ: "와", ヲ: "오",
  ガ: "가", ギ: "기", グ: "구", ゲ: "게", ゴ: "고", ザ: "자", ジ: "지", ズ: "즈", ゼ: "제", ゾ: "조", ダ: "다", ヂ: "지", ヅ: "즈", デ: "데", ド: "도",
  バ: "바", ビ: "비", ブ: "부", ベ: "베", ボ: "보", パ: "파", ピ: "피", プ: "푸", ペ: "페", ポ: "포", ヴ: "부", ヰ: "이", ヱ: "에"
};

const GL_SMALL_VOWEL = { ァ: "아", ィ: "이", ゥ: "우", ェ: "에", ォ: "오", ヮ: "와" };

const GL_SMALL_Y = { ャ: [2, "야"], ュ: [17, "유"], ョ: [12, "요"] };

function gl_hangul_parts(ch) {
  const h = (ch ?? "").charCodeAt(0) - 0xac00;
  return h >= 0 && h <= 11171 ? { cho: Math.floor(h / 588), jung: Math.floor((h % 588) / 28), jong: h % 28 } : null;
}

function gl_hangul_make(p) {
  return String.fromCharCode(0xac00 + (p.cho * 21 + p.jung) * 28 + p.jong);
}

// 가나 조각을 앞 한글에 이어 붙인다. ッ→받침 ㅅ, ン→받침 ㄴ, ー→뺌, 작은 ャュョ→앞 글자 모음과 합침.
function gl_kana_frag_join(acc, frag) {
  let out = acc;
  for (let ch of frag) {
    const code = ch.charCodeAt(0);
    if (code >= 0x3041 && code <= 0x3096) ch = String.fromCharCode(code + 0x60);
    const last = gl_hangul_parts(out.at(-1));
    if (ch === "ー") continue;
    if (ch === "ッ") {
      if (last && !last.jong) out = out.slice(0, -1) + gl_hangul_make({ ...last, jong: 19 });
      continue;
    }
    if (ch === "ン") {
      if (last && !last.jong) out = out.slice(0, -1) + gl_hangul_make({ ...last, jong: 4 });
      else if (!last) out += "응";
      continue;
    }
    if (ch in GL_SMALL_Y) {
      const [jung, alone] = GL_SMALL_Y[ch];
      if (last && !last.jong && last.jung === 20) out = out.slice(0, -1) + gl_hangul_make({ ...last, jung });
      else out += alone;
      continue;
    }
    if (ch in GL_SMALL_VOWEL) {
      out += GL_SMALL_VOWEL[ch];
      continue;
    }
    if (ch in GL_KATA_HANGUL) {
      out += GL_KATA_HANGUL[ch];
      continue;
    }
    return null;
  }
  return out;
}

// 한글에 붙은 세 글자 이하 가나 조각을 옮긴다.
function gl_kana_frag_ko(dst) {
  const s = String(dst ?? "");
  if (!/[ぁ-ゖァ-ヺ]/.test(s)) return s;
  return s.replace(/([가-힣]?)([ぁ-ゖァ-ヺー]+)/g, (m, pre, frag, off) => {
    if (frag.length > 3) return m;
    const before = s[off - 1] ?? "";
    if (!pre && /[ぁ-ゖァ-ヺー]/.test(before)) return m;
    const next = s[off + m.length] ?? "";
    if (!pre && !/[가-힣]/.test(next)) return /^[ッっー]+$/.test(frag) ? "" : m;
    const r = gl_kana_frag_join(pre, frag);
    return r === null ? m : r;
  });
}

// 받침 있을 때 / 없을 때.
const GL_JOSA = [["이라고", "라고"], ["이라는", "라는"], ["이랑", "랑"], ["이나", "나"], ["이야", "야"], ["이여", "여"], ["이며", "며"], ["이란", "란"],
  ["으로", "로"], ["으로서", "로서"], ["은", "는"], ["이", "가"], ["을", "를"], ["과", "와"], ["아", "야"],
  // 한 글자 번역어(サマ → 님)로 바꿀 때 붙는 말(사마라면 → 님이라면, 사마였다 → 님이었다)
  ["이라면", "라면"], ["이라서", "라서"], ["이었다", "였다"], ["이었던", "였던"], ["이었고", "였고"], ["이니까", "니까"]];

// 앞 글자 받침에 맞춘 조사.
function gl_fix_josa(prev_ch, suffix) {
  const p = gl_hangul_parts(prev_ch);
  if (!p || !suffix) return suffix;
  for (const [a, b] of GL_JOSA) {
    if (suffix !== a && suffix !== b) continue;
    if (a === "으로" || a === "으로서") return p.jong && p.jong !== 8 ? a : b;
    return p.jong ? a : b;
  }
  return suffix;
}

// 다른 표기 v가 번역어 g와 닮았는가(자모로 절반 이하 다름, 가타카나 용어는 첫소리도 맞음).
function gl_gloss_like(term, g, v) {
  const vv = /[ぁ-ゖァ-ヺ]/.test(v) ? gl_kana_frag_ko(v) : v;
  if (!vv || vv === g || /[ぁ-ゖァ-ヺ]/.test(vv)) return /[ぁ-ゖァ-ヺ]/.test(v) && vv === g;
  if (GL_UNIFY_BAD_END.some((e) => vv.endsWith(e))) return false;
  if (vv.startsWith(g) || g.startsWith(vv)) return false;
  if (Math.abs(vv.length - g.length) > Math.max(1, Math.floor(g.length / 3))) return false;
  const ja = gl_jamo(g), jb = gl_jamo(vv);
  const e = gl_edit(ja, jb);
  if (e > Math.max(2, Math.floor(Math.max(ja.length, jb.length) * 0.5))) return false;
  if (/^[ァ-ヺー・]+$/.test(term) && !gl_initial_ok(term, vv)) return false;
  return true;
}

// 띄어쓴 번역어의 낱말 하나와 닮았는가.
function gl_gloss_like_word(g, v) {
  const vv = /[ぁ-ゖァ-ヺ]/.test(v) ? gl_kana_frag_ko(v) : v;
  if (!vv || /[ぁ-ゖァ-ヺ]/.test(vv)) return false;
  if (vv === g) return true;
  const ja = gl_jamo(g), jb = gl_jamo(vv);
  return gl_edit(ja, jb) <= Math.max(2, Math.floor(Math.max(ja.length, jb.length) * 0.5));
}

// 항목이 품은 이름들: 괄호를 뗀 말과 세 글자 넘는 가타카나.
function gl_gfix_names(k) {
  const out = new Set([k]);
  // 읽는 법·설명 괄호를 뗀 말(`合成獣（キメラ）` → `合成獣`)로도 센다. 본문에는 괄호 없이 더 많이 나온다.
  const plain = k.replace(/[（(][^（）()]*[）)]/g, "").trim();
  if (plain.length >= 2 && plain !== k) out.add(plain);
  for (const w of k.match(GL_KATA_WORD_RE) ?? []) {
    const t = w.replace(/^[・ー]+|[・ー]+$/g, "");
    if (t.length >= 3) out.add(t);
  }
  return [...out];
}

// 모델의 고친 안(JSON 하나)을 읽는다.
function gl_gfix_parse(text) {
  const s = String(text ?? "").replace(/<think>[\s\S]*?<\/think>/g, "").replace(/```(?:json)?/g, "");
  const i = s.indexOf("{"), j = s.lastIndexOf("}");
  if (i >= 0 && j > i) try { return JSON.parse(s.slice(i, j + 1)); } catch {}
  return gl_parse_objects(s).find((o) => Array.isArray(o.fixes)) ?? null;
}

// 번역어 검사. 괜찮으면 null, 아니면 이유. 빈 글은 지우기라 괜찮다.
function gl_gfix_bad(src, dst, is_ko) {
  if (dst === "") return null;
  if (dst.length > 40) return "너무 길다";
  if (is_ko && (gl_kana(dst) || gl_han(dst))) return "한자·가나가 남았다";
  if (is_ko && !/[가-힣]/.test(dst)) return "한글이 없다";
  if (is_ko && gl_latin_mix(src, dst)) return "원문에 없는 로마자가 섞였다";
  if (/[()（）［］\[\]]/.test(dst)) return "괄호 설명이 붙었다";
  const s = String(src).trim();
  for (const c of ["「", "」", "『", "』"]) if (dst.split(c).length > s.split(c).length) return "원문에 없는 괄호를 붙였다";
  const inner = gl_gbare(s);
  if (/[「」『』]/.test(inner) && gl_brackets(inner) !== gl_brackets(gl_gbare(dst))) return "원문 괄호(『』「」)를 따르지 않았다";
  return null;
}

// 모델 답 하나를 고친 안으로. → { fixes, bad }
function gl_gfix_take(ans, by_src, by_bare, src_hits, is_ko) {
  const mine = new Map();
  const bad = [];
  for (const f of Array.isArray(ans?.fixes) ? ans.fixes : []) {
    const src = String(f?.src ?? "").split(/\s*(?:→|->|⇒)\s*/)[0].trim();
    let dst = String(f?.dst ?? "").trim().replace(/^["'“”]+|["'“”]+$/g, "");
    // 원문에 없는 바깥 괄호(`氷牢 → 『빙뢰』`)는 벗겨서 받는다
    if (!/[「」『』]/.test(src) && /^[『「][^『「」』]*[』」]$/.test(dst)) dst = dst.slice(1, -1).trim();
    if (!src) continue;
    const e = by_src.get(src) ?? by_bare.get(gl_gbare(src)) ?? null;
    if (!e && (dst === "" || src.length < 2 || src_hits(src) < 2)) continue;
    if (e && dst === String(e.dst)) continue;
    if (e && /\s['"‘“「『]/.test(String(e.dst))) dst = dst.replace(/([가-힣])([『「])/g, "$1 $2");
    const why = gl_gfix_bad(src, dst, is_ko);
    if (why) {
      bad.push(`${src} → ${dst}(${why})`);
      continue;
    }
    mine.set(e ? e.id : `new:${src}`, e
      ? { op: dst === "" ? "delete" : "update", id: e.id, fp: e.fp, src: String(e.src), before: String(e.dst), after: dst }
      : { op: "create", src, before: "", after: dst });
  }
  return { fixes: [...mine.values()], bad };
}

// 고친 안이 용어집의 다른 항목과 어긋나면 사용자에게 묻게 한다.
function gl_gfix_cross(proposals, glossary) {
  const final = new Map(glossary.map((g) => [g.id, { src: String(g.src), dst: String(g.dst) }]));
  for (const p of proposals) {
    if (p.op === "create") final.set(`new:${p.src}`, { src: p.src, dst: p.after });
    else if (p.op === "delete") final.delete(p.id);
    else final.set(p.id, { src: p.src, dst: p.after });
  }
  for (const p of proposals) {
    if (p.op === "delete") continue;
    const k = gl_gbare(p.src), t = gl_gtext(gl_gbare(p.after));
    for (const q of final.values()) {
      const k2 = gl_gbare(q.src), t2 = gl_gtext(gl_gbare(q.dst));
      if (k2 === k || !k2 || !t2) continue;
      const clash = (k2.includes(k) && gl_term_hits(k2, k) > 0 && !t2.includes(t)) || (k.includes(k2) && k2.length >= 2 && gl_term_hits(k, k2) > 0 && !t.includes(t2));
      if (clash) {
        p.need_user = true;
        p.note = [p.note, `${q.src} → ${q.dst}와 어긋난다`].filter(Boolean).join("; ");
        break;
      }
    }
  }
}

const GL_RELABEL_MORE = ["들", "인지", "라도", "이라도", "조차", "마저", "밖에", "만큼", "뿐", "이나마", "나마", "이든", "든", "요", "이요", "께서", "에게", "한테"];

// 낱말 뒤에 붙은 말이 조사·아는 말인가.
function gl_relabel_tail_ok(tail) {
  const known = (x) => GL_UNIFY_SUFFIX.has(x) || GL_RELABEL_MORE.includes(x) || GL_JOSA.some(([a, b]) => x === a || x === b);
  if (known(tail)) return true;
  for (let i = 1; i < tail.length; i++) if (known(tail.slice(0, i)) && known(tail.slice(i))) return true;
  return false;
}

// 홀로 용어가 될 수 없는 높임말. 번역할 때 앞말에 맞춰 옮긴다.
const GL_HONORIFICS = new Set(["サマ", "さま", "様", "さん", "サン", "くん", "クン", "君", "ちゃん", "チャン", "殿", "どの", "氏", "たん"]);

// 번역어 따옴표를 원문 괄호(『』「」)에 맞춘다. 맞출 것이 없으면 null.
function gl_pre_quote_fix(src, dst) {
  const s = String(src), d = String(dst);
  for (const [a, b] of [["『", "』"], ["「", "」"]]) {
    if (s.split(a).length !== 2 || s.split(b).length !== 2 || d.includes(a)) continue;
    const m = d.match(/['"‘“「『《〈]([^'"’”」』》〉]+)['"’”」』》〉]/);
    if (m) return d.replace(m[0], a + m[1] + b);
  }
  return null;
}

// 원문의 읽는 법 괄호를 따라 붙인 번역어 괄호를 뗀다(将軍（ジェネラル）級 장군(제네럴)급 → 장군급).
function gl_pre_strip_reading(src, d) {
  const m = String(d).match(/^([^()（）]*?)\s*[(（]([가-힣 ]+)[)）]([^()（）]*)$/);
  if (m && /[（(][ァ-ヺー・]+[）)]/.test(String(src)) && /[가-힣]/.test(m[1]) && !gl_kana(m[1] + m[3]) && !gl_han(m[1] + m[3])) return (m[1] + m[3]).trim();
  return d;
}

const GL_CHO_JAMO = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";

const GL_JONG_JAMO = " ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

// 한 글자 이름과, 그 받침을 다음 글자 첫소리로 늘여 쓴 두 글자인가.
function gl_pre_one_like(one, base) {
  if (base.length !== 2) return false;
  const z = gl_hangul_parts(one), a = gl_hangul_parts(base[0]), b = gl_hangul_parts(base[1]);
  return !!(z && a && b && z.jong > 0 && a.jong === 0 && a.cho === z.cho && a.jung === z.jung && b.jong === 0 && GL_JONG_JAMO[z.jong] === GL_CHO_JAMO[b.cho]);
}

// 긴 항목 번역어에서 짧은 항목 번역어와 닮은 자리를 그 표기로 바꾼다. protect: 건드리지 않을 말. 닮은 자리가 없거나 둘 이상이면 null.
function gl_pre_swap(ld, sd, protect, term = "") {
  const sw = sd.split(/\s+/).filter(Boolean);
  if (!sw.length || sw.some((w) => !/^[가-힣]+$/.test(w))) return null;
  const seq = new RegExp(`[가-힣]+${"(?:[ \\t　]+[가-힣]+)".repeat(sw.length - 1)}`, "g");
  const found = [];
  const last = sw.at(-1);
  const split = (w) => {
    let best = null;
    for (let n = w.length; n >= 1; n--) {
      const base = w.slice(0, n), rest = w.slice(n);
      if (rest && !gl_relabel_tail_ok(rest)) continue;
      if (base === last) return { base, rest };
      const e = gl_edit(gl_jamo(last), gl_jamo(base));
      const like = last.length === 1 ? gl_pre_one_like(last, base) : gl_gloss_like(term, last, base);
      if (like && (best === null || e < best.e)) best = { base, rest, e };
    }
    return best;
  };
  for (let m; (m = seq.exec(ld)); ) {
    const toks = m[0].split(/[ \t　]+/);
    const tail = split(toks.at(-1));
    if (tail !== null && toks.slice(0, -1).every((w, i) => w === sw[i] || gl_gloss_like_word(sw[i], w))) {
      const seg = [...toks.slice(0, -1), tail.base].join(" ");
      if (!protect.some((p) => p === seg || p.includes(seg))) found.push({ at: m.index, len: m[0].length, rest: tail.rest });
    }
    seq.lastIndex = m.index + 1 + (m[0].search(/[ \t　]/) >= 0 ? m[0].search(/[ \t　]/) : m[0].length - 1);
  }
  if (found.length !== 1) return null;
  const f = found[0];
  return ld.slice(0, f.at) + sd + gl_fix_josa(sd.at(-1), f.rest) + ld.slice(f.at + f.len);
}

// 규칙에 어긋난 항목을 모델에 다시 묻는 지시문.
function gl_pre_prompt(dst_lang, group, related, examples) {
  return [
    `일본 만화를 ${dst_lang}로 번역하기 전에 용어집을 검토한다. 아직 번역한 줄은 없다. 프로그램이 아래 항목을 틀렸을 수 있다고 표시했다. 같은 이름이 든 항목은 한 번에 보냈다.`,
    "",
    "용어집 규칙:",
    `- 번역어는 ${dst_lang}로만 쓴다. 한자·가나를 남기지 않는다.`,
    "- 번역어에 괄호 설명(원문 병기, 읽는 법)을 붙이지 않는다. 한 가지 표기만 쓴다.",
    "- 원문 항목에 『』「」가 있으면 번역어에도 같은 괄호를 같은 자리에 쓴다. 원문에 없는 괄호는 붙이지 않는다.",
    "- 같은 이름은 모든 항목에서 같은 표기로 쓴다. 짧은 항목과 그것을 품은 긴 항목이 다르게 적혀 있으면, 아래 표기 원칙에 맞는 쪽으로 둘을 함께 맞춘다.",
    "- 표기 원칙: 가타카나 이름은 원문 소리대로 옮긴다. 인물 이름이 아닌 한자 낱말(기술·별명·물건·칭호)은 일본어 읽기를 소리대로 적지 말고(야미가라스·하야메 같은 표기는 쓰지 않는다) 뜻이 통하는 한국어로 옮긴다. 한자로 된 인물 이름은 일본어 읽기대로 적는다.",
    "- 존칭·조사처럼 홀로 용어가 될 수 없는 것은 항목을 지운다(dst를 빈 문자열로).",
    "",
    "검토할 항목:",
    ...group.map((x, i) => `${i + 1}. ${x.src} → ${x.dst}${x.info ? ` (${x.info})` : ""}\n   표시한 이유: ${x.why}`),
    "",
    related.length ? "관련된 다른 항목(함께 고칠 수 있다):\n" + related.map((g) => `- ${g.src} → ${g.dst}${g.info ? ` (${g.info})` : ""}`).join("\n") : "관련된 다른 항목: 없음",
    "",
    examples.length ? "원문 쓰임:\n" + examples.map((e, i) => `${i + 1}. ${e}`).join("\n") : "원문 쓰임: 없음",
    "",
    "고칠 항목만 fixes에 넣는다. src에는 항목의 원문만 그대로 쓴다(화살표·번역어·설명은 넣지 않는다). 고칠 필요가 없는 항목은 넣지 않는다.",
    "어느 표기가 맞는지 근거가 부족하면(음역과 의역 중 고르기 등) need_user를 true로 한다.",
    "JSON 한 개로만 답한다. 다른 말은 쓰지 않는다:",
    "{\"fixes\": [{\"src\": \"원문\", \"dst\": \"고친 번역어(지우려면 빈 문자열)\"}], \"reason\": \"한국어 한두 문장\", \"need_user\": false}"
  ].join("\n");
}

// 검수 계획(모델 없음): 프로그램이 고칠 것(fixed), 모델에 물을 묶음(groups)과 요청(reqs).
function gl_pre_plan(glossary, items, scope, is_ko, dst_lang, max_groups = 60) {
  const in_scope = (g) => scope === null || scope.has(String(g.src));
  // id → { e, after, reasons }: 프로그램이 고친 최종 번역어
  const fixed = new Map();
  const val = (g) => (fixed.has(g.id) ? fixed.get(g.id).after : String(g.dst));
  const fix = (g, after, why) => {
    const f = fixed.get(g.id) ?? { e: g, after: String(g.dst), reasons: [] };
    f.after = after;
    f.reasons.push(why);
    fixed.set(g.id, f);
  };
  const flags = new Map(); // id → 이유(모델에 물음)
  const flag = (g, why) => flags.set(g.id, [flags.get(g.id), why].filter(Boolean).join("; "));
  // 1) 존칭만 있는 항목, 2) 번역어 정리
  for (const g of glossary) {
    if (!in_scope(g)) continue;
    const k = gl_gbare(g.src);
    if (GL_HONORIFICS.has(k)) {
      fix(g, "", "존칭만 있는 항목은 지운다(번역할 때 앞말에 맞춰 옮긴다)");
      continue;
    }
    let d = String(g.dst).trim();
    if (is_ko) {
      const c = gl_gloss_clean_dst(String(g.src), d);
      if (c !== null && c !== d) {
        fix(g, c, "괄호 설명·원문 글자를 뗐다");
        d = c;
      }
    }
    if (!/[「」『』]/.test(String(g.src)) && /^[『「][^『「」』]*[』」]$/.test(d)) {
      d = d.slice(1, -1).trim();
      fix(g, d, "원문에 없는 바깥 괄호를 뗐다");
    }
    // 가나 조각(알웨ン → 알웬)은 간단 검수와 같은 소리 규칙으로
    if (is_ko && gl_kana(d)) {
      const c = gl_kana_frag_ko(d);
      if (c !== d && !gl_kana(c)) {
        fix(g, c, "가나 조각을 한글 소리로 바꿨다");
        d = c;
      }
    }
    // 원문 읽는 법 괄호를 따라 붙인 번역어 괄호(将軍（ジェネラル）級 → 장군(제네럴)급)는 떼고 한 가지 표기만(장군급)
    if (is_ko) {
      const c = gl_pre_strip_reading(String(g.src), d);
      if (c !== d) {
        d = c;
        fix(g, d, "읽는 법 괄호를 뗐다");
      }
    }
    const q = gl_pre_quote_fix(String(g.src), d);
    if (q !== null && gl_gfix_bad(String(g.src), q, is_ko) === null && gl_gfix_bad(String(g.src), d, is_ko) !== null) {
      fix(g, q, "원문 괄호(『』「」)에 맞췄다");
      d = q;
    }
    const bad = gl_gfix_bad(String(g.src), d, is_ko);
    // 남은 원문 글자를 짚어 준다. "한자·가나가 남았다"만 쓰면 모델이 어느 글자인지 못 찾았다
    const left = [...new Set(d.match(/[ぁ-ゖァ-ヺー㐀-鿿]/g) ?? [])].join("");
    // 섞인 로마자도 짚어 준다(홋카ido → ido)
    const latin = is_ko && gl_latin_mix(String(g.src), d) ? [...new Set(d.match(/[A-Za-z]+/g))].join(", ") : "";
    if (bad) flag(g, `번역어 규칙 어긋남: ${bad}${left ? `(번역어에 남은 원문 글자 ${left}를 한국어로 바꿔야 한다)` : ""}${latin ? `(번역어에 섞인 로마자 ${latin}를 한글로 바꿔야 한다)` : ""}`);
  }
  // 3) 이름을 품은 긴 항목은 짧은 항목 번역어를 따른다
  const live = glossary.filter((g) => !(fixed.has(g.id) && fixed.get(g.id).after === ""));
  const pairs = [];
  for (const S of live) {
    const ks = gl_gbare(S.src);
    const sd = gl_gbare(val(S));
    if (ks.length < 2 || !gl_gtext(sd).length || !/^[가-힣]+(?: [가-힣]+)*$/.test(sd)) continue;
    for (const Lg of live) {
      if (Lg === S || (!in_scope(S) && !in_scope(Lg))) continue;
      const kl = gl_gbare(Lg.src);
      if (kl.length <= ks.length || !kl.includes(ks) || gl_term_hits(kl, ks) <= 0) continue;
      const ld = val(Lg);
      if (gl_gtext(ld).includes(gl_gtext(sd))) continue;
      const protect = live.filter((o) => o !== S && o !== Lg && kl.includes(gl_gbare(o.src)) && gl_gbare(o.src).length >= 2).map((o) => gl_gbare(val(o)));
      const nd = gl_pre_swap(ld, sd, protect, ks);
      if (nd !== null && gl_gfix_bad(String(Lg.src), nd, is_ko) === null) fix(Lg, nd, `${S.src} → ${sd} 표기에 맞췄다`);
      else if (gl_gtext(sd).length >= 2) pairs.push([S, Lg]);
    }
  }
  for (const [S, Lg] of pairs) {
    if (gl_gtext(val(Lg)).includes(gl_gtext(gl_gbare(val(S))))) continue;
    flag(Lg, `품은 항목 ${S.src} → ${val(S)}와 표기가 다르다`);
    flag(S, `이 이름을 품은 ${Lg.src} → ${val(Lg)}와 표기가 다르다`);
  }
  // 4) 남은 것은 모델에: 같은 이름 묶음
  const flagged = glossary.filter((g) => flags.has(g.id) && !(fixed.has(g.id) && fixed.get(g.id).after === ""));
  const keyed = flagged.map((g) => ({ g, k: gl_gbare(g.src), names: gl_gfix_names(gl_gbare(g.src)) }));
  const parent = keyed.map((_, i) => i);
  const find = (i) => (parent[i] === i ? i : (parent[i] = find(parent[i])));
  for (let i = 0; i < keyed.length; i++) for (let j = i + 1; j < keyed.length; j++) {
    const a = keyed[i], b = keyed[j];
    if (a.k.includes(b.k) || b.k.includes(a.k) || a.names.some((n) => n.length >= 3 && b.names.includes(n))) parent[find(i)] = find(j);
  }
  const gmap = new Map();
  keyed.forEach((x, i) => gmap.set(find(i), [...(gmap.get(find(i)) ?? []), x]));
  const groups = [...gmap.values()].slice(0, max_groups);
  const reqs = groups.map((grp, gi) => {
    const own = new Set(grp.map((x) => x.g.id));
    const related = live.filter((o) => !own.has(o.id) && grp.some((x) => {
      const k2 = gl_gbare(o.src);
      return k2.length >= 2 && ((x.k.includes(k2) && gl_term_hits(x.k, k2) > 0) || (k2.includes(x.k) && gl_term_hits(k2, x.k) > 0));
    })).slice(0, 8).map((o) => ({ src: o.src, dst: val(o), info: String(o.info ?? "").slice(0, 40) }));
    const examples = [];
    for (const x of grp) {
      let n = 0;
      for (const it of items) {
        const s = String(it.src);
        const at = s.indexOf(x.k);
        if (at < 0 || gl_term_hits(s, x.k) <= 0) continue;
        examples.push((at > 30 ? "…" : "") + s.slice(Math.max(0, at - 30), at + x.k.length + 30).replace(/\s*\n\s*/g, " / ") + (at + x.k.length + 30 < s.length ? "…" : ""));
        if (++n >= 2) break;
      }
    }
    return { id: `p${gi}`, prompt: gl_pre_prompt(dst_lang, grp.map((x) => ({ src: x.g.src, dst: val(x.g), info: String(x.g.info ?? "").slice(0, 40), why: flags.get(x.g.id) })), related, examples.slice(0, 6)) };
  });
  return { in_scope, fixed, flags, flagged, groups, reqs, val };
}

// 프로그램 안과 모델 답을 합쳐 고친 안 목록으로. → { list, no_fix }
function gl_pre_merge(plan, texts, glossary, items, is_ko) {
  const { fixed, groups, val } = plan;
  // 5) 안 모으기: 프로그램 안 + 모델 안(프로그램이 이미 고친 항목은 모델 안이 이긴다: 모델은 고친 값을 보고 답했다)
  const proposals = new Map();
  for (const [id, f] of fixed) {
    if (f.after === String(f.e.dst)) continue;
    proposals.set(id, { op: f.after === "" ? "delete" : "update", id, fp: f.e.fp, src: String(f.e.src), before: String(f.e.dst), after: f.after, reason: f.reasons.join("; "), by: "프로그램", need_user: false });
  }
  const by_src = new Map(glossary.map((g) => [String(g.src), g]));
  const by_bare = new Map();
  for (const g of glossary) if (!by_bare.has(gl_gbare(g.src))) by_bare.set(gl_gbare(g.src), g);
  const src_hits = (s) => items.reduce((n, it) => n + (String(it.src).includes(s) ? 1 : 0), 0);
  const no_fix = [];
  groups.forEach((grp, gi) => {
    const ans = gl_gfix_parse(texts.get(`p${gi}`));
    if (is_ko && Array.isArray(ans?.fixes)) for (const f of ans.fixes) if (f && typeof f.dst === "string") f.dst = gl_pre_strip_reading(String(f.src ?? ""), f.dst.trim());
    const label = grp.map((x) => `${x.g.src} → ${val(x.g)}`).join(", ");
    if (!ans) {
      no_fix.push({ entries: label, why: texts.has(`p${gi}`) ? "모델 답을 읽지 못했다" : "모델 요청이 실패했다" });
      return;
    }
    // 모델에는 프로그램이 고친 값을 보였으므로, 같은 값이면 안이 아니다
    const shown = new Map(glossary.map((g) => [g.id, { ...g, dst: val(g) }]));
    const { fixes, bad } = gl_gfix_take(ans, new Map([...by_src].map(([s, g]) => [s, shown.get(g.id)])), new Map([...by_bare].map(([s, g]) => [s, shown.get(g.id)])), src_hits, is_ko);
    const reason = String(ans.reason ?? "").trim().slice(0, 200);
    for (const p of fixes) {
      const e = p.id ? glossary.find((g) => g.id === p.id) : null;
      proposals.set(p.id ?? `new:${p.src}`, { ...p, before: e ? String(e.dst) : "", reason, by: "모델", need_user: ans.need_user === true, ...(bad.length ? { note: `버린 안: ${bad.join("; ")}` } : {}) });
    }
    if (!fixes.length) no_fix.push({ entries: label, why: bad.length ? `모델 안이 규칙에 어긋나 버렸다: ${bad.join("; ")}` : "모델이 고칠 것이 없다고 했다" });
  });
  const list = [...proposals.values()];
  gl_gfix_cross(list, glossary);
  return { list, no_fix };
}

const GL_SPLIT_KANA = /[ァ-ヿぁ-ゖー]/;

const GL_SPLIT_HAN = /[㐀-鿿々]/;

// 조각 머리에 올 수 없는 글자(장음, 작은 가나, ン, ッ, 조사 の).
const GL_SPLIT_BAD_HEAD = /^[ーンッァィゥェォャュョヮっゃゅょぁぃぅぇぉんの]/;

// 원문 조각과 번역어 낱말의 닮음(0~1). 가나는 소리, 한자는 한국 한자음이 똑같을 때만, 섞인 조각은 둘을 이어서.
function gl_split_seg_sim(seg, word) {
  const w = String(word).replace(/[^가-힣]/g, "");
  if (!w) return 0;
  const chars = [...seg];
  if (chars.every((c) => GL_SPLIT_KANA.test(c))) {
    const p = kana_phones(seg);
    return p ? phone_sim(p, ko_phones(w)) : 0;
  }
  if (chars.every((c) => GL_SPLIT_HAN.test(c))) {
    const rds = hanja_readings(seg).map((r) => r.replace(/ /g, ""));
    if (rds.includes(w)) return 1;
    // 세 글자 이상은 끝 한 음절만 다른 것도 받는다(冒険者 모험자 ~ 모험가)
    if (chars.length >= 3 && [...w].length === chars.length && rds.some((r) => r.length === w.length && r.slice(0, -1) === w.slice(0, -1))) return 0.67;
    return 0;
  }
  let best = 0;
  for (const ph of mixed_targets(seg)) best = Math.max(best, phone_sim(ph, ko_phones(w)));
  return best;
}

// 원문을 번역어 낱말 수만큼 자른다. 못 자르면 null. → [[원문 조각, 번역어 낱말], …]
function gl_split_one(src, dst) {
  const words = String(dst).trim().split(/\s+/);
  if (words.length < 2) return null;
  // 숫자·로마자가 든 번역어(콜로니 3호, 넘버 J)는 원문 글자와 짝이 맞지 않아 나누지 않는다
  if (words.some((w) => !/^[가-힣]+$/.test(w))) return null;
  const parts0 = String(src).trim().split(/[・=＝\s]+/).filter(Boolean);
  const chars = [...parts0.join("")];
  if (!chars.length || !chars.every((c) => GL_SPLIT_KANA.test(c) || GL_SPLIT_HAN.test(c))) return null;
  const forced = new Set();
  let p = 0;
  for (const x of parts0.slice(0, -1)) forced.add((p += [...x].length));
  const n = chars.length, m = words.length;
  if (n < m) return null;
  const dp = Array.from({ length: n + 1 }, () => Array(m + 1).fill(-1));
  const back = Array.from({ length: n + 1 }, () => Array(m + 1).fill(-1));
  dp[0][0] = 0;
  for (let j = 1; j <= m; j++) for (let i = 1; i <= n; i++) for (let k = j - 1; k < i; k++) {
    if (dp[k][j - 1] < 0) continue;
    let crosses = false;
    for (const f of forced) if (f > k && f < i) crosses = true;
    if (crosses) continue;
    if (k > 0 && GL_SPLIT_BAD_HEAD.test(chars[k])) continue;
    if (k > 0 && chars[k - 1] === "ン" && chars[k] === "グ") continue; // リング / ワールド
    const seg = chars.slice(k, i).join("");
    // 한자 사이에 가나가 둘 이상 낀 조각(爽やか戦)은 한자 낱말을 가른 것이다. 보내는 가나 하나(落ち人)는 된다.
    if (/[㐀-鿿々][ぁ-ゖァ-ヺー]{2,}[㐀-鿿々]/.test(seg)) continue;
    if (GL_SPLIT_KANA.test(seg) && GL_SPLIT_HAN.test(seg) && k > 0 && GL_SPLIT_KANA.test(chars[k - 1]) && GL_SPLIT_KANA.test(chars[k])) continue;
    const sim = gl_split_seg_sim(seg, words[j - 1]);
    if (sim < 0.6) continue;
    const v = dp[k][j - 1] + sim;
    if (v > dp[i][j]) {
      dp[i][j] = v;
      back[i][j] = k;
    }
  }
  if (dp[n][m] < 0) return null;
  const segs = [];
  let i = n;
  for (let j = m; j >= 1; j--) {
    const k = back[i][j];
    let a = chars.slice(k, i).join(""), b = words[j - 1];
    if (a.length > 1 && a.endsWith("の")) {
      a = a.slice(0, -1);
      if (b.length > 1 && b.endsWith("의")) b = b.slice(0, -1);
    }
    segs.unshift([a, b]);
    i = k;
  }
  return segs;
}

// 합친 용어(번역어가 띄어쓰기로 나뉜 항목)를 조각으로 나눌 계획. scope: 볼 원문, keep: 건드리지 않을 원문. → { creates, deletes, splits, failed, conflicts }
function gl_split_plan(glossary, scope = null, keep = new Set(), body = null) {
  const live = glossary.filter((g) => g && g.src && typeof g.dst === "string" && !g.regex);
  const splits = [], failed = [];
  for (const g of live) {
    const src = String(g.src).trim(), dst = String(g.dst).trim();
    if (scope && !scope.has(src)) continue;
    if (keep.has(src) || dst.split(/\s+/).length < 2) continue;
    const segs = gl_split_one(src, dst);
    if (!segs) {
      failed.push({ src, dst });
      continue;
    }
    // 한 글자 조각(氏, 社, 重)은 항목으로 만들지 않는다(원문 곳곳에 걸린다). 번역할 때 앞말과 함께 옮긴다.
    // 높임말만인 조각(くん 군)도 만들지 않는다(번역 전 검수가 지우는 항목, 번역할 때 앞말에 맞춰 옮긴다).
    const parts = segs.filter(([a]) => [...a].length >= 2 && !GL_HONORIFICS.has(a));
    if (!parts.length) {
      failed.push({ src, dst });
      continue;
    }
    splits.push({ g, src, dst, parts });
  }
  const deleting = new Set(splits.map((s) => s.g.id));
  // 이미 있는(지우지 않는) 항목의 번역어가 먼저다. 없으면 여러 합친 용어에서 가장 많이 나온 번역어, 같으면 먼저 나온 것.
  const standing = new Map(live.filter((g) => !deleting.has(g.id)).map((g) => [String(g.src).trim(), String(g.dst).trim()]));
  const votes = new Map();
  for (const s of splits) for (const [a, b] of s.parts) {
    const v = votes.get(a) ?? new Map();
    v.set(b, (v.get(b) ?? 0) + 1);
    votes.set(a, v);
  }
  const chosen = new Map(), conflicts = [];
  for (const [a, v] of votes) {
    const order = [...v.entries()].sort((x, y) => y[1] - x[1]);
    let pick = standing.get(a) ?? order[0][0], by = standing.has(a) ? "용어집에 있던 항목" : "가장 많이 나온 표기";
    if (!standing.has(a) && v.size > 1 && body?.length) {
      // 그 조각이 원문에 있는 번역한 줄에서 각 표기가 몇 줄에 나오나
      const lines = body.filter((r) => r.src.includes(a));
      const cnt = order.map(([d]) => [d, lines.filter((r) => r.dst.includes(d)).length]);
      const best = cnt.reduce((x, y) => (y[1] > x[1] ? y : x));
      if (best[1] > 0) {
        pick = best[0];
        by = `본문에서 많이 쓴 표기(${cnt.map(([d, n]) => `${d} ${n}줄`).join(", ")})`;
      }
    }
    chosen.set(a, pick);
    if (v.size > 1 || (standing.has(a) && !v.has(standing.get(a)))) conflicts.push({ src: a, dsts: [...new Set([...(standing.has(a) ? [standing.get(a)] : []), ...v.keys()])], chosen: pick, by });
  }
  const creates = [];
  for (const [a, b] of chosen) {
    if (standing.has(a)) continue;
    const from = splits.filter((s) => s.parts.some(([x]) => x === a)).map((s) => s.src);
    creates.push({ src: a, dst: b, info: `합친 용어 ${from.slice(0, 3).join(", ")}${from.length > 3 ? " 외" : ""}에서 나눔`, case_sensitive: false, sort: -1 });
  }
  const deletes = splits.map((s) => ({ id: s.g.id, fp: s.g.fp }));
  return { creates, deletes, splits: splits.map((s) => ({ src: s.src, dst: s.dst, parts: s.parts.map(([a, b]) => `${a} ${chosen.get(a) ?? b}`) })), failed, conflicts };
}

// ───────── 용어집 만들기 ─────────
const GL_LANG = { JA: '일본어', KO: '한국어', EN: '영어', ZH: '중국어' };
// 요청 하나에 넣을 원문 글자 수, 넣을 용어가 나와야 하는 줄 수
const GL_CHUNK_CHARS = 3000, GL_MIN_HITS = 2;

// 원문을 요청 하나씩의 덩이로 나눈다.
function gl_chunks(lines, max) {
  const res = [];
  let cur = [], size = 0;
  for (const l of lines) {
    if (size + l.length > max && cur.length) { res.push(cur); cur = []; size = 0; }
    cur.push(l); size += l.length + 1;
  }
  if (cur.length) res.push(cur);
  return res;
}

// 덩이마다 묻는다. 답을 받지 못한 덩이는 반으로 나눠 한 번 더 묻는다. → { texts, failed: 끝내 답을 못 받은 줄 수 }
async function gl_ask_chunks(ask, chunks, prompt) {
  const send = async (list, tag) => {
    const got = await ask(list.map((c, i) => ({ id: `${tag}${i}`, prompt: prompt(c) })));
    return list.map((c, i) => ({ c, text: got[`${tag}${i}`] }));
  };
  const first = await send(chunks, 'g');
  const again = first.filter((x) => x.text == null).flatMap(({ c }) => {
    const half = Math.ceil(c.length / 2);
    return c.length > 1 ? [c.slice(0, half), c.slice(half)] : [c];
  });
  const second = again.length ? await send(again, 'r') : [];
  return {
    texts: [...first, ...second].map((x) => x.text).filter((x) => x != null),
    failed: second.filter((x) => x.text == null).reduce((n, x) => n + x.c.length, 0),
  };
}

// 모델이 뽑은 후보에서 쓸 것만 남긴다. 많이 나온 순서로 [{ src, dst, info }]
function gl_accept(texts, lines, have, target) {
  const cand = new Map();
  for (const text of texts) for (const o of gl_parse_objects(text)) {
    const src = String(o.src ?? '').trim(), dst = String(o.dst ?? '').trim();
    if (src.length < 2 || src.length > 30 || !dst || dst.length > 40 || src === dst) continue;
    const c = cand.get(src) ?? { dst: new Map(), type: new Map(), info: '' };
    c.dst.set(dst, (c.dst.get(dst) ?? 0) + 1);
    const type = String(o.type ?? '').trim();
    if (type) c.type.set(type, (c.type.get(type) ?? 0) + 1);
    if (!c.info && o.info) c.info = String(o.info).trim().slice(0, 60);
    cand.set(src, c);
  }
  const top = (m) => [...m.entries()].sort((a, b) => b[1] - a[1])[0]?.[0] ?? '';
  const known = new Set(have.map((e) => gl_bare(e.src))), res = [];
  for (const [src, c] of cand) {
    if (known.has(gl_bare(src))) continue;   // 적어 둔 용어는 건드리지 않는다
    const hits = lines.reduce((n, l) => n + (l.includes(src) ? 1 : 0), 0);
    if (hits < GL_MIN_HITS) continue;
    let dst = top(c.dst), info = c.info;
    if (!gl_has_target_script(dst, target)) continue;
    if (target === 'KO') {
      const clean = gl_gloss_clean_dst(src, dst);
      if (clean === null) continue;
      if (clean !== dst) { info = [info, `번역어 정리: ${dst}`].filter(Boolean).join(' · '); dst = clean; }
    }
    if (gl_inside_word(lines, src)) continue;
    const type = top(c.type);
    if (/일반|普通|一般|general/i.test(type)) continue;
    res.push({ src, dst, info: [type, info].filter(Boolean).join(' · '), hits });
  }
  return res.sort((a, b) => b.hits - a.hits).map(({ hits, ...e }) => e);
}

/**
 * 용어집을 만든다.
 * lines: 원문(말풍선 하나에 한 줄), have: 이미 적은 용어 [{ src, dst, info }],
 * ask(요청 [{ id, prompt }]) → { id: 답 글 }(답을 못 받은 요청은 빠짐), say(진행 상황 글).
 * → { entries: 넣을 용어, asks: 표기가 갈려 사용자가 고를 것 [{ src, before, after, reason }](after가 비면 지우기), failed: 살피지 못한 줄 수 }
 * 적어 둔 용어는 바꾸지 않는다. 고칠 안이 있으면 asks로만 돌려준다.
 */
globalThis.makeGlossary = async ({ lines, have = [], source = 'JA', target = 'KO', ask, say = () => {} }) => {
  const src_lang = GL_LANG[source] ?? source, dst_lang = GL_LANG[target] ?? target, is_ko = target === 'KO';
  lines = lines.map((l) => l.replace(/\s+/g, ' ').trim()).filter(Boolean);
  if (!lines.length) return { entries: [], asks: [], failed: 0 };
  const chunks = gl_chunks(lines, GL_CHUNK_CHARS);
  say(`원문 ${lines.length}줄에서 고유명사 뽑는 중`);
  const { texts, failed } = await gl_ask_chunks(ask, chunks, (c) => gl_glossary_prompt(src_lang, dst_lang, c.join('\n')));
  if (!texts.length) throw new Error('모델에서 답을 하나도 받지 못했습니다');
  const rows = gl_accept(texts, lines, have, target);
  if (!rows.length) return { entries: [], asks: [], failed };

  // 검수: 프로그램이 고칠 수 있는 것은 고치고, 규칙에 어긋나는데 못 고친 것만 모델에 다시 묻는다
  let n = 0;
  const mine = new Set();
  const add = (e) => { const id = `n${n++}`; mine.add(id); return { id, src: e.src, dst: e.dst, info: e.info }; };
  let list = [...have.map((e, i) => ({ id: `h${i}`, src: e.src, dst: e.dst, info: e.info })), ...rows.map(add)];
  const fresh = new Set(rows.map((r) => r.src));
  const plan = gl_pre_plan(list, lines.map((src) => ({ src })), fresh, is_ko, dst_lang);
  if (plan.reqs.length) say(`용어 ${plan.flagged.length}개의 표기를 다시 확인하는 중`);
  const got = plan.reqs.length ? await ask(plan.reqs) : {};
  const fixes = gl_pre_merge(plan, new Map(Object.entries(got)), list, lines.map((src) => ({ src })), is_ko).list;
  const asks = [];
  for (const p of fixes) {
    const own = p.op === 'create' || mine.has(p.id);
    if (p.need_user || !own) {
      asks.push({ src: p.src, before: p.before, after: p.after, reason: [own ? '' : '적어 둔 용어', p.reason, p.note].filter(Boolean).join(' · ') });
    } else if (p.op === 'create') { list.push(add({ src: p.src, dst: p.after, info: '' })); fresh.add(p.src); }
    else if (p.op === 'delete') list = list.filter((e) => e.id !== p.id);
    else list.find((e) => e.id === p.id).dst = p.after;
  }

  // 합친 용어(번역어가 띄어쓰기로 나뉜 것)는 조각으로 나누고 합친 항목은 지운다. 사용자에게 물을 항목은 그대로 둔다
  const split = gl_split_plan(list, fresh, new Set(asks.map((a) => a.src)));
  const gone = new Set(split.deletes.map((d) => d.id));
  list = [...list.filter((e) => !gone.has(e.id)), ...split.creates.map(add)];
  return { entries: list.filter((e) => mine.has(e.id)).map(({ id, ...e }) => e), asks, failed };
};
})();
