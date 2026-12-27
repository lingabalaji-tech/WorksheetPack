import { Account } from './account';
import { Component, computed, signal } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

const topics = [
  ['arithmetic', 'Times tables', '7 × 6 = ?'],
  ['fractions', 'Fractions', 'What is half of 18?'],
  ['stories', 'Maths stories', 'Each bag holds 8 apples. How many in 3 bags?'],
  ['mental', 'Mental maths', '34 + 19 = ?'],
  ['money', 'Money', '₹50 − ₹18 = ?'],
  ['time', 'Time', 'How many minutes in 2 hours?']
] as const;
type Topic = typeof topics[number][0];
type Recipe = Record<Topic, number> & { grade: number; days: number; table: number; difficulty: string };
type Quote = { total: number; perDay: number; freeCopy: Recipe };
type Plan = { code: string; quota: number; amountPaise: number; period: string };
const defaults: Recipe = { grade: 4, table: 7, difficulty: 'Medium', days: 7,
  arithmetic: 4, fractions: 2, stories: 2, mental: 0, money: 0, time: 0 };
const sum = (r: Recipe) => topics.reduce((n, [key]) => n + r[key], 0);
const draftKey = 'worksheetpack.studio.v1';

function restore(): Recipe {
  try {
    const r = JSON.parse(localStorage.getItem(draftKey) ?? 'null');
    if (r && [1,3,5,7].includes(r.days) && [2,3,4,5].includes(r.grade)
        && ['Easy','Medium','Hard'].includes(r.difficulty)
        && Number.isInteger(r.table) && r.table >= 1 && r.table <= 12
        && topics.every(([key]) => Number.isInteger(r[key]) && r[key] >= 0 && r[key] <= 20)
        && sum(r) <= 20) {
      return Object.fromEntries(Object.keys(defaults).map(k => [k,r[k]])) as Recipe;
    }
  } catch { /* Browser storage may be unavailable. */ }
  return defaults;
}

@Component({
  selector: 'wp-studio', imports:[Account], standalone: true, templateUrl: './studio.html'
})
class Studio {
  readonly topics = topics;
  readonly tables = Array.from({length: 12}, (_, i) => i + 1);
  readonly recipe = signal(restore());
  readonly count = computed(() => sum(this.recipe()));
  readonly total = computed(() => this.count() * this.recipe().days);
  readonly quote = signal<Quote | null>(null);
  readonly checkoutEnabled = signal(false);
  readonly plans = signal<Plan[]>([]);
  readonly status = signal('');
  readonly storageWarning = signal(false);
  readonly busy = signal(false);

  constructor() {
    fetch('/api/v1/plans').then(async response => {
      if (response.ok) {
        const data = await response.json();
        this.plans.set(data.plans);
        this.checkoutEnabled.set(data.checkoutEnabled === true);
      }
    }).catch(() => this.plans.set([]));
  }

  change(patch: Partial<Recipe>) {
    const next = {...this.recipe(), ...patch};
    if (sum(next) > 20 || topics.some(([k]) => next[k] < 0)) return;
    this.recipe.set(next);
    this.quote.set(null);
    this.status.set('');
    try { localStorage.setItem(draftKey, JSON.stringify(next)); }
    catch { this.storageWarning.set(true); }
  }

  adjust(key: Topic, by: number) {
    this.change({[key]: this.recipe()[key] + by});
  }

  clear() {
    this.change({arithmetic:0, fractions:0, stories:0, mental:0, money:0, time:0});
  }

  async review() {
    const draft = this.recipe();
    if (!sum(draft) || this.busy()) return;
    this.busy.set(true);
    this.status.set('Checking your pack…');
    try {
      const response = await fetch('/api/v1/exports/check', {
        method: 'POST', headers: {'Content-Type':'application/json'},
        body: JSON.stringify(draft), signal: AbortSignal.timeout(10000)
      });
      if (!response.ok) throw Error();
      const quote: Quote = await response.json();
      if (draft === this.recipe()) {
        this.quote.set(quote);
        this.status.set('Pack checked. No credit used.');
      }
    } catch {
      if (draft === this.recipe()) this.status.set('Could not check your pack. Your selections are still here. Try again.');
    } finally { this.busy.set(false); }
  }
}
bootstrapApplication(Studio).catch(() => console.error('Studio could not start.'));
