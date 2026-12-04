<?php
declare(strict_types=1);
require_once __DIR__ . '/api.php';

function csrf_check(): void {
    $sent = (string)($_POST['csrf'] ?? '');
    if (!hash_equals((string)$_SESSION['csrf'], $sent)) {
        http_response_code(400);
        exit('Ungültige Anfrage. Bitte lade die Seite neu.');
    }
}

function current_user(): ?array {
    if (empty($_SESSION['rfg_user']['username'])) return null;

    // Status bei jedem Seitenaufruf prüfen, damit gesperrte/gelöschte Konten
    // nicht mit einer alten PHP-Sitzung weiterarbeiten können.
    $status = rfg_api('/api/user-status', [
        'username' => (string)$_SESSION['rfg_user']['username']
    ]);

    if (empty($status['success'])) {
        $_SESSION = [];
        session_regenerate_id(true);
        return null;
    }

    $_SESSION['rfg_user'] = [
        'username' => (string)($status['username'] ?? ''),
        'displayName' => (string)($status['displayName'] ?? ''),
        'role' => (string)($status['role'] ?? 'user'),
        'hasBetaAccess' => (bool)($status['hasBetaAccess'] ?? false),
        'mustChangePassword' => (bool)($status['mustChangePassword'] ?? false),
    ];

    return $_SESSION['rfg_user'];
}

function require_login(): array {
    $user = current_user();
    if (!$user) {
        header('Location: login.php');
        exit;
    }
    return $user;
}
