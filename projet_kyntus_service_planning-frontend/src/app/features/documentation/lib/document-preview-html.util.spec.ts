import { sanitizeDocumentPreviewHtml, urlDangereuse } from './document-preview-html.util';

describe('sanitizeDocumentPreviewHtml (v122)', () => {
  it('retire les scripts et les attributs on…', () => {
    const out = sanitizeDocumentPreviewHtml(
      '<p onclick="alert(1)">Bonjour</p><script>alert(2)</script><img src="x" onerror="alert(3)">',
    );
    expect(out).toContain('Bonjour');
    expect(out).not.toContain('<script');
    expect(out).not.toContain('onclick');
    expect(out).not.toContain('onerror');
  });

  it('retire les liens javascript: et les iframes', () => {
    const out = sanitizeDocumentPreviewHtml(
      '<a href="javascript:alert(1)">lien</a><a href="java\tscript:alert(1)">lien2</a><iframe src="https://x"></iframe>',
    );
    expect(out).not.toContain('javascript');
    expect(out).not.toContain('<iframe');
    expect(out).toContain('lien');
  });

  it('garde la mise en page : tableaux, styles, images intégrées', () => {
    const html =
      '<html><head><style>.t{color:red}</style></head><body>' +
      '<table class="t"><tr><td style="font-weight:bold">A</td></tr></table>' +
      '<img src="data:image/png;base64,iVBORw0KGgo=" alt="logo"></body></html>';
    const out = sanitizeDocumentPreviewHtml(html);
    expect(out).toContain('<style>.t{color:red}</style>');
    expect(out).toContain('<table class="t">');
    expect(out).toContain('font-weight:bold');
    expect(out).toContain('data:image/png;base64');
  });

  it('refuse les data: actives mais accepte les images', () => {
    expect(urlDangereuse('data:text/html;base64,PHNjcmlwdD4=')).toBeTrue();
    expect(urlDangereuse('data:image/svg+xml;base64,PHN2Zz4=')).toBeTrue();
    expect(urlDangereuse('data:image/jpeg;base64,/9j/')).toBeFalse();
    expect(urlDangereuse('https://exemple.fr/doc.pdf')).toBeFalse();
  });

  it('vide ou nul → chaîne vide', () => {
    expect(sanitizeDocumentPreviewHtml('')).toBe('');
    expect(sanitizeDocumentPreviewHtml(null)).toBe('');
  });
});
