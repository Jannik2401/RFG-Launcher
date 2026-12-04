<?php
declare(strict_types=1);
require_once __DIR__ . '/config.php';

function rfg_api(string $endpoint, array $payload = []): array {
    if (!function_exists('curl_init')) {
        return ['success' => false, 'message' => 'PHP-cURL ist auf dem Webhosting nicht aktiviert.'];
    }

    $url = RFG_API_BASE_URL . $endpoint;
    $ch = curl_init($url);
    curl_setopt_array($ch, [
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_CONNECTTIMEOUT => 8,
        CURLOPT_TIMEOUT => 15,
        CURLOPT_SSL_VERIFYPEER => true,
        CURLOPT_SSL_VERIFYHOST => 2,
        CURLOPT_HTTPHEADER => ['Content-Type: application/json', 'Accept: application/json'],
    ]);

    if ($payload !== []) {
        curl_setopt($ch, CURLOPT_POST, true);
        curl_setopt($ch, CURLOPT_POSTFIELDS, json_encode($payload, JSON_THROW_ON_ERROR));
    }

    $body = curl_exec($ch);
    $error = curl_error($ch);
    $status = (int)curl_getinfo($ch, CURLINFO_RESPONSE_CODE);
    curl_close($ch);

    if ($body === false || $error !== '') {
        return ['success' => false, 'message' => 'Account-Server ist momentan nicht erreichbar.'];
    }

    $data = json_decode($body, true);
    if (!is_array($data)) {
        return ['success' => false, 'message' => 'Ungültige Antwort vom Account-Server.'];
    }

    if ($status >= 500) {
        return ['success' => false, 'message' => 'Der Account-Server hat einen Fehler gemeldet.'];
    }

    return $data;
}
