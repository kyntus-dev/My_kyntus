const NORM = (s) => String(s || "").trim();

function isReferentTechnique(role) {
  const r = NORM(role);
  return r === "Référent technique" || r === "Referent technique" || r === "Coach";
}

function isChefDeProjet(role) {
  const r = NORM(role);
  return r === "Chef de projet" || r === "RP";
}

function isPilote(role) {
  const r = NORM(role);
  return r === "Pilote" || r === "Employee";
}

function isAdminRh(role) {
  const r = NORM(role);
  return r === "Admin" || r === "RH";
}

/**
 * Mappe un rôle JWT MyKyntus vers les capacités KCQ historiques
 * (admin | cq | management | pilote). Formateur n'a pas d'accès CQ.
 */
function mapMyKyntusRole(myRole) {
  const r = NORM(myRole);
  if (isAdminRh(r)) {
    return { kcqRole: "admin", kcqRoles: ["admin", "management", "cq"], scopeMode: "all" };
  }
  if (r === "Qualiticien") {
    return { kcqRole: "cq", kcqRoles: ["cq"], scopeMode: "all" };
  }
  if (r === "Superviseur") {
    return { kcqRole: "management", kcqRoles: ["management"], scopeMode: "superviseur" };
  }
  if (isReferentTechnique(r)) {
    return { kcqRole: "management", kcqRoles: ["management"], scopeMode: "coach" };
  }
  if (r === "Manager") {
    return { kcqRole: "management", kcqRoles: ["management"], scopeMode: "pole" };
  }
  if (isChefDeProjet(r)) {
    return { kcqRole: "management", kcqRoles: ["management"], scopeMode: "department" };
  }
  if (isPilote(r)) {
    return { kcqRole: "pilote", kcqRoles: ["pilote"], scopeMode: "self" };
  }
  return { kcqRole: "pilote", kcqRoles: [], scopeMode: "none" };
}

function hasKcqRole(user, ...allowed) {
  if (!user) return false;
  const roles = Array.isArray(user.kcqRoles) && user.kcqRoles.length
    ? user.kcqRoles
    : [user.role].filter(Boolean);
  return allowed.some((a) => roles.includes(a));
}

/**
 * v191 — « Accès par rôle » / « Accès par compte » font foi pour tous les rôles : une rubrique CQ accordée que le
 * profil historique du rôle ne couvre pas ajoute la capacité correspondante (strictement additif : les droits par
 * défaut sont déjà couverts, rien ne change à l'installation). Le périmètre suit celui du droit accordé.
 * @param {{kcqRole: string, kcqRoles: string[], scopeMode: string}} mapped profil du rôle
 * @param {Map<string, string>} perms « écran.Verbe » → périmètre (Global, Pole, Cellule, Service, Self)
 */
function completerParDroits(mapped, perms) {
  const roles = new Set(mapped.kcqRoles || []);
  const has = (...r) => r.some((x) => roles.has(x));
  const portee = (cle) => {
    const p = String(perms.get(cle) || "").toLowerCase();
    if (p === "global") return "all";
    if (p === "self") return "self";
    return "managed";
  };
  let scopeMode = mapped.scopeMode;
  const ajouter = (role, cle) => {
    if (roles.has(role)) return;
    roles.add(role);
    if (!scopeMode || scopeMode === "none") scopeMode = portee(cle);
  };
  if (!has("cq", "management", "admin")) {
    if (perms.has("cq.evaluations.View")) ajouter("management", "cq.evaluations.View");
    else if (perms.has("cq.coaching.View")) ajouter("management", "cq.coaching.View");
  }
  if (!has("pilote") && perms.has("cq.self.View")) ajouter("pilote", "cq.self.View");
  if (!has("cq", "admin") && (perms.has("cq.parametres.View") || perms.has("cq.parametres.Configure")))
    ajouter("cq", perms.has("cq.parametres.Configure") ? "cq.parametres.Configure" : "cq.parametres.View");
  if (!has("admin") && (perms.has("cq.admin.View") || perms.has("cq.admin.Configure")))
    ajouter("admin", perms.has("cq.admin.Configure") ? "cq.admin.Configure" : "cq.admin.View");
  const kcqRoles = [...roles];
  if (!kcqRoles.length) return { ...mapped, kcqRoles: [], scopeMode: mapped.scopeMode };
  const ordre = ["admin", "cq", "management", "pilote"];
  const kcqRole = mapped.kcqRoles && mapped.kcqRoles.length ? mapped.kcqRole : ordre.find((r) => roles.has(r));
  return { kcqRole, kcqRoles, scopeMode: scopeMode || "self" };
}

module.exports = {
  completerParDroits,
  mapMyKyntusRole,
  hasKcqRole,
  isReferentTechnique,
  isChefDeProjet,
  isPilote,
  isAdminRh,
};
