package com.example.dtc_digitizingcontract

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import io.flutter.plugin.common.BinaryMessenger
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.StandardMethodCodec
import java.io.File
import java.security.KeyStore
import java.security.MessageDigest
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Single-queue cache for unsubmitted scans. All names below the cache root
 * are generated locally. The manifest is committed after its pages. */
class ScanDraftStore(context: Context) {
    private val root = File(context.cacheDir, "pending_scans_v1")
    private val key by lazy {
        val alias = "contrack.scan.draft.v1"
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        store.getKey(alias, null) as? SecretKey ?: KeyGenerator.getInstance(
            KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore"
        ).apply {
            init(KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build())
        }.generateKey()
    }

    fun bind(messenger: BinaryMessenger) {
        val channel = MethodChannel(messenger, "com.contrack/scan_draft",
            StandardMethodCodec.INSTANCE, messenger.makeBackgroundTaskQueue())
        channel.setMethodCallHandler { call, result ->
            try {
                val scope = requireNotNull(call.argument<String>("scope"))
                require(scope.isNotBlank())
                val id = MessageDigest.getInstance("SHA-256").digest(scope.toByteArray())
                    .joinToString("") { "%02x".format(it) }
                val dir = File(root, id)
                val name = call.argument<String>("name") ?: "index"
                require(name == "index" || name.matches(Regex("[a-f0-9]{32}")))
                val file = AtomicFile(File(dir, name))
                val aad = "$id/$name".toByteArray()
                fun available(names: List<String>) = names.all { entry ->
                    entry.matches(Regex("[a-f0-9]{32}")) && File(dir, entry).length() > 28
                }
                when (call.method) {
                    "available" -> result.success(available(requireNotNull(call.argument<List<String>>("names"))))
                    "read" -> {
                        if (name == "index") purgeExpired()
                        val bytes = try { file.readFully() } catch (_: java.io.FileNotFoundException) { null }
                        result.success(bytes?.let { decrypt(it, aad) })
                    }
                    "write" -> {
                        // Never replace the previous manifest with a broken one if
                        // Android evicted a file while the editor was open.
                        if (name == "index") check(available(requireNotNull(call.argument<List<String>>("keep"))))
                        val plain = requireNotNull(call.argument<ByteArray>("bytes"))
                        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
                        cipher.init(Cipher.ENCRYPT_MODE, key)
                        cipher.updateAAD(aad)
                        val sealed = cipher.doFinal(plain)
                        check(cipher.iv.size == 12)
                        check(dir.isDirectory || dir.mkdirs())
                        val stream = file.startWrite()
                        try {
                            stream.write(cipher.iv)
                            stream.write(sealed)
                            file.finishWrite(stream)
                        } catch (e: Exception) {
                            file.failWrite(stream)
                            throw e
                        }
                        if (name == "index") {
                            val keep = requireNotNull(call.argument<List<String>>("keep")).toSet()
                            dir.listFiles()?.filter { it.name != "index" && it.name !in keep }?.forEach { it.delete() }
                        }
                        result.success(null)
                    }
                    "complete" -> {
                        val token = requireNotNull(call.argument<String>("token"))
                        require(token.isNotBlank())
                        if (file.baseFile.exists()) {
                            val index = org.json.JSONObject(String(decrypt(file.readFully(), aad), Charsets.UTF_8))
                            if (index.optString("token") == token) clear(dir)
                        }
                        result.success(null)
                    }
                    "clear" -> {
                        clear(dir)
                        result.success(null)
                    }
                    else -> result.notImplemented()
                }
            } catch (_: Exception) {
                result.error("DRAFT_STORAGE", "Không đọc hoặc lưu được bản nháp.", null)
            }
        }
    }

    private fun decrypt(blob: ByteArray, aad: ByteArray): ByteArray {
        require(blob.size >= 28)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(128, blob, 0, 12))
        cipher.updateAAD(aad)
        return cipher.doFinal(blob, 12, blob.size - 12)
    }

    private fun clear(dir: File) {
        if (!dir.exists()) return
        dir.listFiles()?.forEach { check(it.delete() || !it.exists()) }
        check(dir.delete() || !dir.exists())
    }

    private fun purgeExpired() {
        val cutoff = System.currentTimeMillis() - 24L * 60 * 60 * 1000
        root.listFiles()?.filter { it.isDirectory && it.lastModified() < cutoff }
            ?.forEach { runCatching { clear(it) } }
    }
}
