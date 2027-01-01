# Image du serveur SignTower. Elle contient aussi les programmes à installer sur les écrans et les PC Windows.

# 1. Les deux programmes Windows, fabriqués sous Linux. Le serveur les propose à /client et /poste.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS windows
RUN apt-get update -q && apt-get install -yq --no-install-recommends nsis && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY Directory.Build.props signtower.ico ./
COPY Commun Commun
COPY Client Client
COPY Poste Poste
COPY Marque Marque
COPY Installateurs Installateurs
RUN dotnet publish Client -c Release -r win-x64 --self-contained -p:DebugType=none -o /prog/client -v q \
 && dotnet publish Poste -c Release -r win-x64 --self-contained -p:DebugType=none -o /prog/poste -v q
RUN v=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props) && mkdir /sortie && cd Installateurs \
 && for p in client poste; do makensis -V2 -INPUTCHARSET UTF8 -DVERSION="$v" -DSRC=/prog -DOUT=/sortie "$p.nsi" || exit 1; done \
 && mv "/sortie/SignTower-Client-$v.exe" /sortie/SignTower-Client.exe && mv "/sortie/SignTower-Poste-$v.exe" /sortie/SignTower-Poste.exe

# 2. Le serveur.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS serveur
ARG TARGETARCH
WORKDIR /src
COPY Directory.Build.props ./
COPY Commun Commun
COPY Server Server
RUN dotnet publish Server -c Release -a "$TARGETARCH" --no-self-contained -p:DebugType=none -o /app -v q && rm -f /app/appsettings*.json

# 3. L'image finale, avec les outils de conversion : FFmpeg pour les vidéos, LibreOffice pour les présentations.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update -q \
 && apt-get install -yq --no-install-recommends ffmpeg libreoffice-impress curl tzdata libldap2 libfontconfig1 \
      fonts-liberation fonts-dejavu-core fonts-crosextra-carlito fonts-crosextra-caladea fonts-noto-color-emoji \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=serveur /app ./
COPY --from=windows /sortie ./client/
# L'application pour TV Android, si elle a été déposée dans tv/ avant la fabrication.
COPY tv/ ./client/
COPY docker/entree.sh /usr/local/bin/entree.sh
ENV ASPNETCORE_HTTP_PORTS= DataDir=/data MediaDir=/media PUID=1000 PGID=1000 TZ=Europe/Paris HOME=/tmp LANG=C.UTF-8
VOLUME ["/data", "/media"]
EXPOSE 8085 8443
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s CMD curl -fsS http://127.0.0.1:8085/api/health > /dev/null || exit 1
ENTRYPOINT ["entree.sh"]
CMD ["dotnet", "SignTower.Serveur.dll"]
LABEL org.opencontainers.image.title="SignTower" \
      org.opencontainers.image.licenses="AGPL-3.0-only" \
      org.opencontainers.image.description="Affichage dynamique (digital signage) et messages d'alerte sur les écrans d'un bâtiment" \
      org.opencontainers.image.source="https://github.com/bbtoff/signtower"
