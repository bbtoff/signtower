<p align="center">
  <img src="Marque/signtower.gif" alt="Logo animé de SignTower : une tour dont le sommet est un écran, surmontée d'un feu d'alerte" width="380">
</p>

<p align="center"><strong>L'affichage dynamique (digital signage) de votre bâtiment, avec des messages d'alerte en complément.</strong></p>

<p align="center">
  <a href="#installer-sur-unraid">Unraid</a> ·
  <a href="#installer-avec-docker-compose">Docker</a> ·
  <a href="#composer">Composer</a> ·
  <a href="#programmer">Programmer</a> ·
  <a href="#prévenir-en-cas-durgence">Alerte</a> ·
  <a href="#ajouter-un-écran">Écrans</a> ·
  <a href="#in-english">English</a>
</p>

SignTower est un logiciel d'**affichage dynamique**, ou **digital signage**, à héberger soi-même. Vos affiches, vidéos, PDF et présentations passent sur les écrans du bâtiment : hall, cafétéria, salle d'attente, atelier. Vous choisissez à distance ce que chaque écran montre, et à quel moment. Un bouton peut aussi afficher un message d'alerte sur tous les écrans et tous les PC, [en complément](#prévenir-en-cas-durgence) de votre vrai système d'alarme.

Le serveur est une image Docker. Il se gère depuis un navigateur, et vos fichiers restent chez vous.

![Une alerte est déclenchée : l'écran du hall passe au rouge, la page montre quels appareils l'ont affichée, puis l'alerte est levée](docs/alerte.gif)

## Déposer

Glissez vos fichiers dans la page. Images, vidéos, PDF, PowerPoint : SignTower convertit ce que les écrans ne savent pas lire.

![Une vidéo et une présentation sont déposées, puis converties ; l'attente est accélérée](docs/deposer.gif)

## Composer

Choisissez un modèle, puis glissez vos contenus dans les zones. Les listes de lecture, l'heure, la météo, un agenda et un texte qui défile s'ajoutent de la même façon.

![Une liste de lecture, l'heure, la météo et un texte défilant sont placés sur l'écran](docs/composer.gif)

Vérifiez avec l'aperçu, puis cochez les écrans.

![La composition est vérifiée, puis publiée sur un écran](docs/publier.gif)

## Programmer

Tel jour, à telle heure, tel contenu. À l'heure dite, il prend la place de la présentation permanente, qui revient ensuite toute seule.

![Une information est programmée à 10 h, puis s'affiche sur l'écran du hall](docs/programmer.gif)

Chacun son rôle : lecture seule, contributeur, éditeur ou administrateur. Les contenus d'une personne peuvent aussi attendre votre accord avant de s'afficher.

## Prévenir en cas d'urgence

Une personne habilitée clique sur « Urgence », puis maintient le bon message deux secondes. Les écrans passent en plein écran, et une fenêtre s'ouvre sur les PC Windows équipés. Après une alerte ou un exercice, un compte rendu dit quels appareils ont affiché le message, et en combien de temps.

> [!IMPORTANT]
> **SignTower n'est pas un système d'alarme ou de sécurité, et ne remplace pas un vrai système d'urgence.** Il n'est ni certifié ni prévu pour répondre à une obligation légale, comme l'alarme incendie ou l'alerte d'un plan de mise en sûreté.
>
> Il peut être utile pour **des exercices**, en **complément** de votre système d'alarme, ou pour **dépanner** en attendant mieux. Ne comptez jamais sur lui seul : une panne de réseau, de courant, du serveur ou d'un appareil peut empêcher un message de s'afficher.
>
> En cas de danger, déclenchez d'abord l'alarme du bâtiment et appelez les secours. Les textes fournis sont des exemples, à faire valider par le responsable de la sécurité.

L'alerte est désactivée au départ. Un administrateur l'active dans l'onglet « Postes ».

---

## Installer sur Unraid

1. Dans un terminal Unraid, copiez le modèle :

   ```bash
   wget -O /boot/config/plugins/dockerMan/templates-user/my-SignTower.xml https://raw.githubusercontent.com/bbtoff/signtower/main/unraid/signtower.xml
   ```

2. Onglet « Docker », « Add Container », puis choisissez **SignTower** dans la liste « Template ».
3. Réglez le **dossier des médias**, là où iront vos images et vos vidéos, puis cliquez sur « Apply ».
4. Ouvrez les « Logs » du conteneur, notez le **code d'installation**, puis ouvrez la page de SignTower et créez votre compte.

![Page du premier démarrage : code d'installation, identifiant et mot de passe](docs/premier-demarrage.png)

## Installer avec Docker Compose

```bash
mkdir signtower && cd signtower
curl -O https://raw.githubusercontent.com/bbtoff/signtower/main/docker-compose.yml
docker compose up -d
docker compose logs signtower   # affiche le code d'installation
```

Ouvrez ensuite `http://ADRESSE-DU-SERVEUR:8085`.

### Réglages

| Réglage | Au départ | À quoi il sert |
| --- | --- | --- |
| `/media` | à choisir | Dossier des images, des vidéos et des PDF |
| `/data` | à choisir | Réglages, comptes, clés et captures. À sauvegarder et à garder à l'abri |
| Port `8085` | 8085 | Pages de gestion, écrans et PC |
| Port `8443` | 8443 | Pages de gestion chiffrées. Gardez le même numéro des deux côtés |
| `TZ` | `Europe/Paris` | Fuseau horaire de la programmation |
| `PUID`, `PGID` | 1000, 1000 (99, 100 sur Unraid) | Compte qui possède les fichiers |
| `AdresseEcrans` | vide | Adresse du serveur vue des écrans, par exemple `http://192.168.1.10:8085`. Vide : celle que vous utilisez dans le navigateur |
| `HttpsLibre` | vide | Entrée de secours : `true` rouvre l'adresse non chiffrée si le HTTPS obligatoire ne fonctionne plus |

> [!WARNING]
> SignTower est fait pour un réseau local. N'ouvrez jamais ses ports directement sur internet.

## Ajouter un écran

1. Sur le PC Windows relié au téléviseur, ouvrez `http://ADRESSE-DU-SERVEUR:8085/client` et installez le programme. Windows affiche un avertissement, car il n'est pas signé : « Informations complémentaires », puis « Exécuter quand même ».
2. L'écran affiche son adresse et un code PIN.
3. Recopiez-les dans SignTower, onglet « Écrans ». Ouvrez SignTower par l'adresse du serveur, pas par « localhost ».

![L'adresse et le code PIN d'un nouvel écran sont recopiés, puis l'écran s'allume](docs/ajouter.gif)

L'écran ne se met pas en veille, envoie régulièrement une capture de ce qu'il affiche, et continue avec sa copie des contenus si le serveur ne répond plus. Le serveur doit pouvoir le joindre sur le port 8087 pendant l'ajout.

Pour les messages sur les PC de travail, installez le programme proposé à l'adresse `/poste`, avec la clé donnée dans l'onglet « Postes ».

L'application pour TV Android est dans le dossier `Android`. Elle n'est pas encore jointe à l'image.

## Mettre à jour

L'onglet « Paramètres » signale les nouvelles versions : le serveur consulte GitHub toutes les 6 heures. Sur Unraid, cliquez sur « Update ». Avec Compose : `docker compose pull && docker compose up -d`. Vos données et vos médias sont conservés, et les écrans continuent pendant ce temps.

## Fabriquer l'image soi-même

```bash
git clone https://github.com/bbtoff/signtower && cd signtower
docker build -t signtower .
```

Tout se fabrique sous Linux, y compris les deux programmes Windows.

## In English

SignTower is self-hosted digital signage for a building, with a button that shows an alert message on every screen and Windows PC at once. Drag and drop images, videos, PDF and PowerPoint files, split the screen into zones, schedule by day and hour, and see what each screen is showing. It runs as a Docker container, with an Unraid template. The interface is in French only for now. On first start, read the setup code in the container logs.

**SignTower is not an alarm or life-safety system and does not replace one.** It is not certified and is not meant to meet any legal requirement. It can help with drills, or as a complement or stopgap. Never rely on it alone.

## Licence

SignTower est un logiciel libre, sous licence [AGPL-3.0](LICENSE). Vous pouvez l'utiliser, le modifier et le partager. Si vous diffusez une version modifiée, ou la proposez à d'autres par le réseau, vous devez aussi leur donner son code.

Il est fourni sans garantie, dans les limites prévues par la loi : voir les articles 15 à 17 de la licence.

## Logiciels et données utilisés

FFmpeg, LibreOffice, .NET, PDFium et SkiaSharp. Météo : MET Norway (CC BY 4.0). Villes : GeoNames (CC BY 4.0). Police du logo : Sora (OFL).

<sub>Les séquences montrent la vraie interface, avec des contenus, une météo et des appareils fictifs. Certaines sont accélérées.</sub>
