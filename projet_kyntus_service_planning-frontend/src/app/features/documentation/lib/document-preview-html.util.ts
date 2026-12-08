/**
 * v122 — Nettoyage de l'HTML des aperçus de documents (modèles HTML, conversion Word par mammoth).
 *
 * L'aperçu était inséré tel quel (`bypassSecurityTrustHtml`) : un modèle contenant un script
 * s'exécutait chez la personne qui l'ouvrait. Ici on retire tout ce qui peut exécuter du code
 * (balises actives, attributs `on…`, liens `javascript:`), et on garde la mise en page :
 * tableaux, styles, images intégrées, titres, listes.
 */

const BALISES_RETIREES = new Set([
  'script', 'iframe', 'frame', 'frameset', 'object', 'embed', 'applet', 'link', 'meta', 'base',
  'form', 'input', 'button', 'textarea', 'select', 'option', 'noscript', 'template', 'portal',
  'foreignobject', 'animate', 'set', 'animatemotion', 'animatetransform', 'handler', 'listener',
]);

const ATTRIBUTS_URL = new Set([
  'href', 'src', 'xlink:href', 'action', 'formaction', 'background', 'poster', 'srcset', 'data', 'codebase',
  'cite', 'longdesc', 'lowsrc', 'dynsrc',
]);

const ATTRIBUTS_RETIRES = new Set(['srcdoc', 'formaction', 'ping']);

/** URL qui exécuterait du code (ou chargerait un document HTML/SVG actif). */
export function urlDangereuse(valeur: string): boolean {
  const v = valeur.replace(/[\u0000- \u007f-\u009f]+/g, '').toLowerCase();
  if (v.startsWith('javascript:') || v.startsWith('vbscript:') || v.startsWith('livescript:')) return true;
  if (v.startsWith('data:')) {
    return !/^data:image\/(png|jpe?g|gif|webp|bmp|x-emf|x-wmf|emf|wmf|tiff?);/.test(v);
  }
  return false;
}

function styleDangereux(valeur: string): boolean {
  const v = valeur.replace(/[\s\\]+/g, '').toLowerCase();
  return v.includes('expression(') || v.includes('javascript:') || v.includes('vbscript:') || v.includes('-moz-binding') || v.includes('behavior:');
}

function nettoyerElement(el: Element): void {
  for (const enfant of Array.from(el.children)) {
    const nom = enfant.tagName.toLowerCase();
    if (BALISES_RETIREES.has(nom)) {
      enfant.remove();
      continue;
    }
    for (const attr of Array.from(enfant.attributes)) {
      const a = attr.name.toLowerCase();
      if (a.startsWith('on') || ATTRIBUTS_RETIRES.has(a)) {
        enfant.removeAttribute(attr.name);
        continue;
      }
      if (ATTRIBUTS_URL.has(a) && urlDangereuse(attr.value)) {
        enfant.removeAttribute(attr.name);
        continue;
      }
      if (a === 'style' && styleDangereux(attr.value)) {
        enfant.removeAttribute(attr.name);
      }
    }
    if (nom === 'a' && enfant.getAttribute('target')) {
      enfant.setAttribute('rel', 'noopener noreferrer');
    }
    if (nom === 'style' && styleDangereux(enfant.textContent ?? '')) {
      enfant.remove();
      continue;
    }
    nettoyerElement(enfant);
  }
}

/** HTML d'aperçu sans rien d'exécutable. Les styles du `<head>` sont conservés. */
export function sanitizeDocumentPreviewHtml(raw: string | null | undefined): string {
  if (!raw?.trim()) return '';
  if (typeof DOMParser === 'undefined') {
    return raw.replace(/&/g, '&amp;').replace(/</g, '&lt;');
  }
  const doc = new DOMParser().parseFromString(raw, 'text/html');
  const styles = Array.from(doc.head?.querySelectorAll('style') ?? []);
  const conteneur = doc.createElement('div');
  for (const s of styles) conteneur.appendChild(s.cloneNode(true));
  for (const n of Array.from(doc.body?.childNodes ?? [])) conteneur.appendChild(n.cloneNode(true));
  nettoyerElement(conteneur);
  return conteneur.innerHTML;
}
