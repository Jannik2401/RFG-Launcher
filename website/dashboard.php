<?php
declare(strict_types=1);
require_once __DIR__ . '/includes/auth.php';
$user = require_login();
?>
<!doctype html>
<html lang="de">
<head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>RFG Team – Dashboard</title><link rel="stylesheet" href="assets/style.css">
</head>
<body>
<header class="topbar"><a class="brand" href="dashboard.php">RFG <span>TEAM</span></a><form method="post" action="logout.php"><input type="hidden" name="csrf" value="<?= e((string)$_SESSION['csrf']) ?>"><button class="secondary" type="submit">Abmelden</button></form></header>
<main class="content">
  <section class="welcome"><p class="eyebrow">TEAM HUB</p><h1>Hallo, <?= e($user['displayName']) ?>!</h1><p class="muted">Du bist mit deinem RFG-Launcher-Konto angemeldet.</p></section>
  <section class="cards">
    <article class="card"><span class="muted">Benutzername</span><strong><?= e($user['username']) ?></strong></article>
    <article class="card"><span class="muted">Rolle</span><strong><?= e($user['role']) ?></strong></article>
    <article class="card"><span class="muted">Beta-Zugang</span><strong><?= $user['hasBetaAccess'] ? 'Aktiv' : 'Nicht aktiviert' ?></strong></article>
  </section>
  <?php if ($user['mustChangePassword']): ?><div class="notice">Für dein Konto ist ein Passwortwechsel vorgesehen. Bitte ändere dein Passwort über den dafür vorgesehenen Launcher-Account-Prozess.</div><?php endif; ?>
  <p class="muted footnote">Dies ist die erste Integrationsstufe. Teamfunktionen wie Aufgaben, Support und Termine können darauf aufbauen.</p>
</main>
</body></html>
