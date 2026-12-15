import type { User } from '../../features/users/users-module';

type UserGuidSource = Pick<User, 'guid'> & { Guid?: string };

export function resolveUserGuid(user: UserGuidSource | null | undefined): string {
  if (!user) return '';
  // v164 : un « guid » vide ne masque plus un « Guid » renseigné (réponses en camelCase ou PascalCase).
  return [user.guid, user.Guid].map((v) => String(v ?? '').trim()).find((v) => v.length > 0) ?? '';
}

type StoredUser = {
  subjectId?: string;
  guid?: string;
  Guid?: string;
  id?: string | number;
};

/**
 * GUID acteur pour les appels métier : priorité JWT subjectId → guid Planning → id dashed.
 * Les listes « Mes formations » s’appuient surtout sur le JWT côté API ; ce helper reste utile
 * pour les écrans qui passent encore un employeeId explicite.
 */
export function resolveCurrentUserGuid(): string {
  try {
    const raw = localStorage.getItem('user');
    if (!raw) return '';
    const user = JSON.parse(raw) as StoredUser;
    const fromSubject = String(user.subjectId ?? '').trim();
    if (fromSubject.includes('-')) return fromSubject;
    const fromGuid = String(user.guid ?? user.Guid ?? '').trim();
    if (fromGuid.includes('-')) return fromGuid;
    const fromId = String(user.id ?? '').trim();
    if (fromId.includes('-')) return fromId;
    return '';
  } catch {
    return '';
  }
}
