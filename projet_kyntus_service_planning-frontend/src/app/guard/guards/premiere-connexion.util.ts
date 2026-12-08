/** Page où la personne choisit son mot de passe (seule page ouverte tant qu'elle ne l'a pas fait). */
export const PAGE_MOT_DE_PASSE = '/mon-mot-de-passe';

/** v131 — Chemin à imposer, ou null : la page du mot de passe reste toujours accessible. */
export function redirectionPremiereConnexion(doitChanger: boolean, url: string): string | null {
  if (!doitChanger) return null;
  const chemin = (url || '/').split(/[?#]/)[0];
  return chemin === PAGE_MOT_DE_PASSE ? null : `${PAGE_MOT_DE_PASSE}?premiere=1`;
}
