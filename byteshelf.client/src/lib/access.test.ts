import { describe, expect, it } from 'vitest';
import { permissionWithin } from './access';

describe('permissionWithin', () => {
  it('holds each permission within itself and everything it allows', () => {
    expect(permissionWithin('read', 'read')).toBe(true);
    expect(permissionWithin('read', 'addOnly')).toBe(true);
    expect(permissionWithin('addOnly', 'addOnly')).toBe(true);
    expect(permissionWithin('read', 'readWrite')).toBe(true);
    expect(permissionWithin('addOnly', 'readWrite')).toBe(true);
    expect(permissionWithin('readWrite', 'readWrite')).toBe(true);
  });

  it('refuses a permission that asks more than is held', () => {
    expect(permissionWithin('addOnly', 'read')).toBe(false);
    expect(permissionWithin('readWrite', 'read')).toBe(false);
    expect(permissionWithin('readWrite', 'addOnly')).toBe(false);
  });
});
