<?php
declare(strict_types=1);
require_once __DIR__ . '/includes/auth.php';

if (current_user()) {
    header('Location: dashboard.php');
    exit;
}

$error = '';
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    csrf_check();
    $username = trim((string)($_POST['username'] ?? ''));
    $password = (string)($_POST['password'] ?? '');

    if ($username === '' || $password === '') {
        $error = 'Bitte Benutzername und Passwort eingeben.';
    } else {
        $result = rfg_api('/api/login', [
            'username' => $username,
            'password' => $password,
            'autoLogin' => true
        ]);

        if (!empty($result['success'])) {
            session_regenerate_id(true);
            $_SESSION['rfg_user'] = [
                'username' => (string)$result['username'],
                'displayName' => (string)($result['displayName'] ?? $result['username']),
                'role' => (string)($result['role'] ?? 'user'),
                'hasBetaAccess' => (bool)($result['hasBetaAccess'] ?? false),
                'mustChangePassword' => (bool)($result['mustChangePassword'] ?? false),
            ];
            header('Location: dashboard.php');
            exit;
        }

        $error = (string)($result['message'] ?? 'Anmeldung fehlgeschlagen.');
    }
}
?>
<!doctype html>
<html lang="de">
<head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>RFG Team – Login</title><link rel="stylesheet" href="assets/style.css">
</head>
<body class="auth-page">
<main class="panel auth-panel">
  <div class="brand">RFG <span>TEAM</span></div>
  <h1>Willkommen zurück</h1>
  <p class="muted">Melde dich mit deinem RFG-Launcher-Konto an.</p>
  <?php if ($error !== ''): ?><div class="error"><?= e($error) ?></div><?php endif; ?>
  <form method="post" autocomplete="on">
    <input type="hidden" name="csrf" value="<?= e((string)$_SESSION['csrf']) ?>">
    <label>Benutzername<input name="username" required maxlength="64" autocomplete="username"></label>
    <label>Passwort<input type="password" name="password" required autocomplete="current-password"></label>
    <button type="submit">Anmelden</button>
  </form>
  <p class="tiny">Ein Konto für Launcher und Team-Website.</p>
</main>
</body></html>
