// Keeps the Companion Scan sign-in session in the iOS Keychain. Called by SecureSessionStore in
// Assets/CompanionScan/UI/CompanionAccountSession.cs; built into iOS players only, with ARC.
#import <Foundation/Foundation.h>
#import <Security/Security.h>
#include <stdlib.h>
#include <string.h>

static NSString *const CompanionScanKeychainService = @"com.companionintelligence.companionscan.session";

static NSMutableDictionary *CompanionScanKeychainQuery(const char *key)
{
    NSString *account = key != NULL ? [NSString stringWithUTF8String:key] : nil;
    if (account.length == 0)
    {
        return nil;
    }

    return [@{
        (__bridge id)kSecClass: (__bridge id)kSecClassGenericPassword,
        (__bridge id)kSecAttrService: CompanionScanKeychainService,
        (__bridge id)kSecAttrAccount: account,
    } mutableCopy];
}

// Replaces the stored value. Returns 1 when the Keychain accepted it.
int CompanionScanKeychainSave(const char *key, const char *value)
{
    NSMutableDictionary *query = CompanionScanKeychainQuery(key);
    if (query == nil || value == NULL)
    {
        return 0;
    }

    SecItemDelete((__bridge CFDictionaryRef)query);
    query[(__bridge id)kSecValueData] = [NSData dataWithBytes:value length:strlen(value)];
    // Readable only while the device is unlocked, and never restored onto another device.
    query[(__bridge id)kSecAttrAccessible] = (__bridge id)kSecAttrAccessibleWhenUnlockedThisDeviceOnly;
    return SecItemAdd((__bridge CFDictionaryRef)query, NULL) == errSecSuccess ? 1 : 0;
}

// Returns a UTF-8 copy of the stored value, or NULL. The caller frees it with CompanionScanKeychainFree.
char *CompanionScanKeychainLoad(const char *key)
{
    NSMutableDictionary *query = CompanionScanKeychainQuery(key);
    if (query == nil)
    {
        return NULL;
    }

    query[(__bridge id)kSecReturnData] = @YES;
    query[(__bridge id)kSecMatchLimit] = (__bridge id)kSecMatchLimitOne;
    CFTypeRef result = NULL;
    if (SecItemCopyMatching((__bridge CFDictionaryRef)query, &result) != errSecSuccess || result == NULL)
    {
        return NULL;
    }

    NSData *data = (__bridge_transfer NSData *)result;
    char *value = calloc(data.length + 1, 1);
    if (value != NULL)
    {
        memcpy(value, data.bytes, data.length);
    }

    return value;
}

void CompanionScanKeychainFree(char *value)
{
    free(value);
}

void CompanionScanKeychainDelete(const char *key)
{
    NSMutableDictionary *query = CompanionScanKeychainQuery(key);
    if (query != nil)
    {
        SecItemDelete((__bridge CFDictionaryRef)query);
    }
}
