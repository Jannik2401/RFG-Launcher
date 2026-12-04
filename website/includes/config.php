<?php
declare(strict_types=1);

if (session_status() !== PHP_SESSION_ACTIVE) {
    $https = (!empty($_SERVER['HTTPS']) && $_SERVER['HTTPS'] !== 'off');
    session_name('rfg_team_session');
    session_set_cookie_params([
        'lifetime' => 0,
        'path' => '/',
        'secure' => $https,
        'httponly' => true,
        'samesite' => 'Lax',
    ]);
    session_start();
}

define('RFG_API_BASE_URL', rtrim((string)getenv('RFG_API_BASE_URL'), '/'));

if (RFG_API_BASE_URL === '' || !str_starts_with(RFG_API_BASE_URL, 'https://')) {
    http_response_code(500);
    exit('RFG_API_BASE_URL muss auf eine HTTPS-Adresse des Account-Servers zeigen.');
}

function e(string $value): string {
    return htmlspecialchars($value, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
}

if (empty($_SESSION['csrf'])) {
    $_SESSION['csrf'] = bin2hex(random_bytes(32));
}
