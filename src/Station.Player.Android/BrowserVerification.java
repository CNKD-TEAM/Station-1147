// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.content.Intent;
import android.net.Uri;
import android.os.SystemClock;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.security.SecureRandom;

// The browser only sees a public challenge. The return URI carries no result.
final class BrowserVerification {
    static final String RETURN_URI = "station1147://verification/return";
    final String verifier;
    final Uri page;
    final PlayerActivity.Verified task;
    private final long started = SystemClock.elapsedRealtime();

    BrowserVerification(String purpose, PlayerActivity.Verified task) throws NoSuchAlgorithmException {
        this.task = task;
        byte[] random = new byte[32];
        new SecureRandom().nextBytes(random);
        verifier = hex(random);
        String challenge = hex(MessageDigest.getInstance("SHA-256").digest(verifier.getBytes(StandardCharsets.UTF_8)));
        page = Uri.parse(StationApi.SITE + "/native-verify.html").buildUpon()
                .appendQueryParameter("app", "android").appendQueryParameter("purpose", purpose)
                .fragment(challenge).build();
    }

    boolean expired() { return SystemClock.elapsedRealtime() - started >= 180000L; }

    Intent open() {
        return new Intent(Intent.ACTION_VIEW, page).addCategory(Intent.CATEGORY_BROWSABLE)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
    }

    static boolean isReturn(Intent intent) {
        return intent != null && Intent.ACTION_VIEW.equals(intent.getAction())
                && RETURN_URI.equals(intent.getDataString());
    }

    private static String hex(byte[] bytes) {
        StringBuilder result = new StringBuilder(bytes.length * 2);
        for (byte b : bytes) result.append(Character.forDigit((b & 255) >>> 4, 16)).append(Character.forDigit(b & 15, 16));
        return result.toString().toUpperCase(java.util.Locale.ROOT);
    }
}
