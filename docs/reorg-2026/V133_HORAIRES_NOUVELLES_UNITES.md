# v133 — Horaires des unités créées par la réorganisation

Constat du 08/12/2026, diagnostic du pôle Technicien : la liste des collaborateurs (v130) a créé les unités BtoB,
R&C, Prestations réseau & Malfaçons et Support technicien (contrat Bytel TISSEO). Elles n'ont pas d'horaires,
donc :
- pas de génération de planning, donc absentes de « Planning de l'équipe » et des renforts samedi (ces écrans
  partent des plannings publiés) ;
- pas de créneau proposé aux agents dans les demandes exceptionnelles, ni au choix d'un renfort.

Corrections :
- Automatique (code) : quand un agent arrive dans une unité sans horaires (annuaire, liste des collaborateurs,
  réaffectation), les horaires modèles de l'unité qu'il quitte y sont recopiés. Une seule fois : jamais si l'unité
  a déjà des horaires, jamais pour un planning saisi à la main (Facturation). Seuls les horaires mono-mode sont copiés.
- Rattrapage (installateur) : pour chaque unité active avec des agents mais sans horaires, on recopie les horaires
  de l'unité où ses agents étaient planifiés ces 5 dernières semaines (la plus fréquente). Aperçu d'abord, puis
  accord. Les identifiants créés sont sauvegardés et peuvent être retirés (mode annuler).
- Ensuite, plannings à générer pour ces unités (S50 à partir de demain, S51), puis à valider : les écrans suivent.
