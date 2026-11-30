import type { EChartsCoreOption } from 'echarts/core';
import type { GlpiTableau, GlpiTechnicien } from './glpi-dashboard.models';
import { classementSupport, libellePas } from './glpi-dashboard.util';

/** Couleurs lues dans le thème courant (clair / sombre) : les graphiques suivent la bascule. */
export interface ThemeGraphique {
  texte: string;
  discret: string;
  trait: string;
  fond: string;
  bleu: string;
  vert: string;
  orange: string;
  rouge: string;
  violet: string;
  gris: string;
}

/** En mode sombre, le bleu Kyntus (marine) est trop foncé sur fond sombre : on prend sa nuance claire. */
export function lireTheme(sombre = false): ThemeGraphique {
  const t = (n: string, d: string) => {
    if (typeof document === 'undefined') return d;
    return getComputedStyle(document.body).getPropertyValue(n).trim() || d;
  };
  return {
    texte: t('--text-primary', '#0f172a'),
    discret: t('--text-muted', '#64748b'),
    trait: t('--border-color', '#e2e8f0'),
    fond: t('--bg-card', '#ffffff'),
    bleu: sombre ? t('--soft-blue', '#60a5fa') : t('--electric-blue', '#2563eb'),
    vert: t('--success', '#16a34a'),
    orange: t('--warning', '#d97706'),
    rouge: t('--danger', '#dc2626'),
    violet: '#7c3aed',
    gris: '#94a3b8',
  };
}

function infobulle(th: ThemeGraphique, trigger: 'axis' | 'item') {
  return {
    trigger,
    backgroundColor: th.fond,
    borderColor: th.trait,
    textStyle: { color: th.texte, fontSize: 12 },
    confine: true,
  };
}

function axe(th: ThemeGraphique) {
  return {
    axisLabel: { color: th.discret, fontSize: 11 },
    axisLine: { lineStyle: { color: th.trait } },
    splitLine: { lineStyle: { color: th.trait, type: 'dashed' as const } },
    axisTick: { show: false },
  };
}

/** Tickets créés par étage (barres horizontales, toutes les lignes affichées, même à 0). */
export function optionsEtages(t: GlpiTableau, th: ThemeGraphique): EChartsCoreOption {
  const lignes = [...t.parEtage].reverse();
  return {
    grid: { left: 8, right: 36, top: 8, bottom: 8, containLabel: true },
    tooltip: infobulle(th, 'axis'),
    xAxis: { type: 'value', minInterval: 1, ...axe(th) },
    yAxis: { type: 'category', data: lignes.map((e) => e.libelle), ...axe(th), splitLine: { show: false } },
    series: [{
      type: 'bar',
      name: 'Tickets créés',
      data: lignes.map((e) => ({
        value: e.tickets,
        segment: `etage:${e.cle}`,
        itemStyle: { color: e.cle === 'sans-lieu' || e.cle === 'non-precise' ? th.gris : th.bleu },
      })),
      barMaxWidth: 18,
      itemStyle: { borderRadius: [0, 4, 4, 0] },
      label: { show: true, position: 'right', color: th.discret, fontSize: 11 },
      cursor: 'pointer',
    }],
  };
}

const COULEUR_STATUT: Record<string, keyof ThemeGraphique> = {
  nouveau: 'violet', 'en-cours': 'bleu', 'en-attente': 'orange', resolu: 'vert', clos: 'gris',
};

/** Répartition par statut des tickets créés sur la période (anneau ; Nouveau et Planifié restent listés à 0). */
export function optionsStatuts(t: GlpiTableau, th: ThemeGraphique): EChartsCoreOption {
  return {
    tooltip: { ...infobulle(th, 'item'), formatter: '{b} : {c} ({d} %)' },
    legend: { bottom: 0, left: 'center', textStyle: { color: th.discret, fontSize: 11 }, icon: 'circle', itemWidth: 8, itemHeight: 8 },
    series: [{
      type: 'pie',
      radius: ['52%', '74%'],
      center: ['50%', '44%'],
      avoidLabelOverlap: true,
      label: { show: false },
      itemStyle: { borderColor: th.fond, borderWidth: 2 },
      data: t.parStatut.map((s) => ({
        name: s.libelle,
        value: s.tickets,
        segment: `statut:${s.cle}`,
        itemStyle: { color: th[COULEUR_STATUT[s.cle] ?? 'gris'] },
      })),
      cursor: 'pointer',
    }],
  };
}

/** Évolution : créés, résolus, clôturés par jour / semaine / mois. */
export function optionsEvolution(t: GlpiTableau, th: ThemeGraphique): EChartsCoreOption {
  const x = t.evolution.map((p) => libellePas(p.debut, t.periode.pas));
  const serie = (name: string, cle: 'crees' | 'resolus' | 'clos', couleur: string, segment: string) => ({
    type: 'line',
    name,
    data: t.evolution.map((p) => ({ value: p[cle], segment })),
    smooth: 0.25,
    symbolSize: 5,
    lineStyle: { width: 2, color: couleur },
    itemStyle: { color: couleur },
  });
  return {
    grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
    tooltip: infobulle(th, 'axis'),
    legend: { top: 0, right: 0, textStyle: { color: th.discret, fontSize: 11 }, icon: 'roundRect', itemWidth: 12, itemHeight: 4 },
    xAxis: { type: 'category', data: x, boundaryGap: false, ...axe(th), splitLine: { show: false } },
    yAxis: { type: 'value', minInterval: 1, ...axe(th) },
    series: [
      serie('Créés', 'crees', th.bleu, 'crees'),
      serie('Résolus', 'resolus', th.vert, 'resolus'),
      serie('Clôturés', 'clos', th.gris, 'clos'),
    ],
  };
}

/** Performance Support IT : tickets uniques résolus et/ou clôturés par membre du groupe. */
export function optionsSupport(liste: readonly GlpiTechnicien[], mode: 'resolus' | 'clos' | 'tous', th: ThemeGraphique): EChartsCoreOption {
  const lignes = classementSupport(liste, mode).reverse();
  const serie = (name: string, cle: 'resolus' | 'clos' | 'tous', couleur: string) => ({
    type: 'bar',
    name,
    data: lignes.map((m) => ({ value: m[cle], segment: `technicien:${m.id}:${cle}` })),
    barMaxWidth: 14,
    itemStyle: { color: couleur, borderRadius: [0, 4, 4, 0] },
    label: { show: true, position: 'right', color: th.discret, fontSize: 11 },
    cursor: 'pointer',
  });
  const series = mode === 'tous'
    ? [serie('Résolus', 'resolus', th.vert), serie('Clôturés', 'clos', th.gris), serie('Total (tickets uniques)', 'tous', th.bleu)]
    : [mode === 'resolus' ? serie('Résolus', 'resolus', th.vert) : serie('Clôturés', 'clos', th.gris)];
  return {
    grid: { left: 8, right: 36, top: mode === 'tous' ? 30 : 8, bottom: 8, containLabel: true },
    tooltip: infobulle(th, 'axis'),
    legend: mode === 'tous' ? { top: 0, right: 0, textStyle: { color: th.discret, fontSize: 11 }, itemWidth: 10, itemHeight: 8 } : undefined,
    xAxis: { type: 'value', minInterval: 1, ...axe(th) },
    yAxis: { type: 'category', data: lignes.map((m) => m.nom), ...axe(th), splitLine: { show: false } },
    series,
  };
}

/** Incidents par catégorie : les 8 premières, le reste regroupé (le tableau à côté donne tout). */
export function optionsCategories(t: GlpiTableau, th: ThemeGraphique): EChartsCoreOption {
  const palette = [th.bleu, th.vert, th.orange, th.violet, th.rouge, '#0891b2', '#db2777', '#65a30d'];
  const cats = t.categoriesIncidents.categories;
  const tete = cats.slice(0, 8);
  const reste = cats.slice(8).reduce((n, c) => n + c.incidents, 0);
  const data = tete.map((c, i) => ({
    name: c.libelle,
    value: c.incidents,
    segment: `categorie:${c.id}`,
    itemStyle: { color: c.id === 0 ? th.gris : palette[i % palette.length] },
  }));
  if (reste > 0) data.push({ name: 'Autres catégories', value: reste, segment: '', itemStyle: { color: th.trait } });
  return {
    tooltip: { ...infobulle(th, 'item'), formatter: '{b} : {c} ({d} %)' },
    series: [{
      type: 'pie',
      radius: ['50%', '76%'],
      center: ['50%', '50%'],
      label: { show: false },
      itemStyle: { borderColor: th.fond, borderWidth: 2 },
      data,
      cursor: 'pointer',
    }],
  };
}
