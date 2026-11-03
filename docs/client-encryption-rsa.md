# DAoC game client RSA encryption (1.127, 1.130)

OpenDAoC can accept the RSA key transport and subsequent RC4 packet encryption used by the
1.127 and 1.130 game clients. Support is disabled by default. It applies to protocol versions 1.127
and 1.130, the versions it has been tested with; other client versions keep their existing
handshake and packet handling. For 1.127 clients it takes precedence over
`client_enable_encryption_rc4`: a bundled RC4 key from a 1.127 client is ignored.

## Key and client setup

Generate a dedicated RSA key pair for the deployed `game1127.dll`. Its embedded public-key
record has a 129-byte modulus slot, so use a 1032-bit RSA key. The server reads the private key as a PEM file
through .NET `RSA.ImportFromPem`; the command below produces PKCS#8 PEM:

```sh
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:1032 \
  -pkeyopt rsa_keygen_pubexp:65537 -out game-rsa-private.pem
```

Keep the private PEM on the server and outside source control. The server resolves
`client_rsa_private_key_file` relative to `/etc/blackthorn-srv`; the default is
`game-rsa-private.pem`, resulting in `/etc/blackthorn-srv/game-rsa-private.pem`. A value such as
`config/game-rsa-private.pem` resolves to `/etc/blackthorn-srv/config/game-rsa-private.pem`. Set
`client_enable_encryption_rsa` to `true` through the usual server-property configuration and
restart the server. Both properties are read at startup only: changing them takes effect at the next
restart. Startup fails if encryption is enabled and the private key cannot be loaded.

With RSA encryption on, the server requires the client's first packet after the version exchange
to be a valid RSA key transport for normal accounts. A client patched to run without encryption,
or one whose embedded public key does not match the server private key, is allowed to send only
the login packet so the account privilege can be checked. Accounts with `PrivLevel > 1` may
continue without encryption; normal player accounts with `PrivLevel == 1` are disconnected. This
prevents normal players from logging in unencrypted while `client_enable_encryption_rsa` is enabled.

With RSA encryption off, a client that encrypts is disconnected after the version exchange,
and the server logs why. A client patched to run without encryption is handled like any other
plaintext client.

The client must have the **matching public key embedded in `game1127.dll`**. Both versions expect
a LibTomCrypt public-key blob in its key slot; copying a PEM file alongside the client does not
change that key. A stock client with its original public key will not work with a newly generated
private key. The Blackthorn launcher must also leave `game1127.dll`'s encryption mode enabled;
this repository's Windows launcher now skips its legacy encryption-disabling patch for that
filename. If the login flow uses `login.dll`, its separate key setup is outside the scope of this
game-server transport feature.

The server decrypts the client's RSA key transport using the game's OAEP variant, then uses the
recovered RC4 session key for every packet it sends afterwards: TCP packets, UDP packets sent
over TCP, and UDP datagrams. In a UDP frame the size stays in clear; the counter, code and payload
are encrypted, as the client expects. The client's own packets are encrypted over TCP only; its
UDP datagrams stay unencrypted.
