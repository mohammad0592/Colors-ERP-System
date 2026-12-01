import { describe, expect, it } from 'vitest';
import { PAGE_SIZE, pageQuery } from './paging';

describe('pageQuery (section 19.41)', () => {
  it('asks for the first page with the filters given', () => {
    const query = new URLSearchParams(
      pageQuery({ openOnly: true, scope: 'RawOnly' }, null),
    );

    expect(query.get('openOnly')).toBe('true');
    expect(query.get('scope')).toBe('RawOnly');
    expect(query.get('after')).toBeNull();
    expect(query.get('size')).toBe(String(PAGE_SIZE));
  });

  it('carries the cursor for the next page', () => {
    const query = new URLSearchParams(pageQuery({}, 'MTIzfDQ1Ng', 10));

    expect(query.get('after')).toBe('MTIzfDQ1Ng');
    expect(query.get('size')).toBe('10');
  });

  it('leaves out a filter that is not set, rather than sending it blank', () => {
    const query = new URLSearchParams(
      pageQuery(
        { search: '', productId: null, colorId: undefined, status: 'Shipped' },
        null,
      ),
    );

    expect(query.has('search')).toBe(false);
    expect(query.has('productId')).toBe(false);
    expect(query.has('colorId')).toBe(false);
    expect(query.get('status')).toBe('Shipped');
  });

  it('keeps a search with spaces and symbols intact', () => {
    const query = new URLSearchParams(pageQuery({ search: 'LB03W & 50%' }, null));

    expect(query.get('search')).toBe('LB03W & 50%');
  });
});
