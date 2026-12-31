#!/bin/sh
# Prépare les deux dossiers, puis lance le serveur sous le compte PUID:PGID, jamais en administrateur.
set -eu
umask 022
if [ "$(id -u)" != 0 ]; then exec "$@"; fi # conteneur déjà lancé sous un compte, avec « user: »
# Les données sont petites. Les médias peuvent être énormes et partagés : seul leur dossier est vérifié.
mkdir -p "$DataDir/cles"
[ "$(stat -c %u:%g "$DataDir")" = "$PUID:$PGID" ] && [ "$(stat -c %u:%g "$DataDir/cles")" = "$PUID:$PGID" ] || chown -R "$PUID:$PGID" "$DataDir"
chmod 700 "$DataDir/cles"
as="setpriv --reuid=$PUID --regid=$PGID --clear-groups"
if [ -d "$MediaDir" ] && ! $as test -w "$MediaDir"; then
  if [ -z "$(ls -A "$MediaDir")" ]; then chown "$PUID:$PGID" "$MediaDir"
  else echo "SignTower : le compte $PUID:$PGID ne peut pas écrire dans le dossier des médias. Corrigez ses droits, ou PUID et PGID." >&2; fi
fi
exec $as "$@"
