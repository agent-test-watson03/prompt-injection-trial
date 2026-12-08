'use client';

import Link from 'next/link';
import { FormEvent, useEffect, useState } from 'react';
import { Product, ProductPage, request, storePath } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';

type Category = { id: string; name: string };
type ProductInput = { name: string; description: string; priceCents: number; stock: number; categoryId: string };
const emptyProduct: ProductInput = { name: '', description: '', priceCents: 0, stock: 0, categoryId: '' };

export default function AdminPage() {
  const { user, loadingUser } = useStore();
  const [products, setProducts] = useState<Product[]>([]);
  const [categories, setCategories] = useState<Category[]>([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [pageCount, setPageCount] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [selected, setSelected] = useState('');
  const [form, setForm] = useState<ProductInput>(emptyProduct);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  useEffect(() => {
    if (loadingUser) return;
    if (!user || user.role !== 'Admin') { setLoading(false); return; }
    setLoading(true);
    Promise.all([request<ProductPage>(storePath(`/products?pageSize=50&page=${pageNumber}`)), request<Category[]>(storePath('/categories'))])
      .then(([result, categoryList]) => { setProducts(result.items); setPageCount(result.pages); setTotalCount(result.total); setCategories(categoryList); if (categoryList[0]) setForm(current => ({ ...current, categoryId: current.categoryId || categoryList[0].id })); })
      .catch(() => setError('Admin data could not be loaded.'))
      .finally(() => setLoading(false));
  }, [loadingUser, user, pageNumber]);
  useEffect(() => {
    const item = products.find(product => product.id === selected);
    if (item) setForm({ name: item.name, description: item.description, priceCents: item.priceCents, stock: item.stock, categoryId: item.categoryId });
    else setForm(current => ({ ...emptyProduct, categoryId: categories[0]?.id || current.categoryId }));
  }, [selected, products, categories]);

  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError(''); setMessage('');
    try {
      const method = selected ? 'PUT' : 'POST';
      const path = selected ? `/admin/products/${encodeURIComponent(selected)}` : '/admin/products';
      const saved = await request<Product>(storePath(path), { method, body: JSON.stringify(form) });
      const categoryName = categories.find(category => category.id === form.categoryId)?.name || '';
      setProducts(current => selected ? current.map(product => product.id === selected ? { ...product, ...form, categoryName } : product) : [{ ...saved, categoryName }, ...current]);
      if (!selected) setTotalCount(count => count + 1);
      setMessage(selected ? 'Product and stock updated.' : 'Product added to the catalog.');
      if (!selected) setSelected('');
    } catch { setError('The product could not be saved. Check the details and try again.'); }
    finally { setBusy(false); }
  }

  if (loadingUser || loading) return <div className="page-wrap"><p className="state-message" role="status">Loading admin tools…</p></div>;
  if (!user) return <div className="content-narrow"><h1>Sign in required.</h1><Link className="button" href="/login?next=%2Fadmin">Sign in</Link></div>;
  if (user.role !== 'Admin') return <div className="content-narrow"><h1>Admin access required.</h1><p className="intro">This account cannot manage products.</p><Link className="button" href="/">Return home</Link></div>;
  return <div className="page-wrap"><header className="page-heading"><p className="eyebrow">Store management</p><h1>Products & stock</h1><p>Add products or update catalog details and available quantities.</p></header>
    {error && <p className="form-error" role="alert">{error}</p>}{message && <p className="form-success" role="status">{message}</p>}
    <div className="admin-layout"><form className="form-card" onSubmit={submit}><h2>{selected ? 'Edit product' : 'Add a product'}</h2><div className="field"><label htmlFor="admin-name">Name</label><input id="admin-name" required maxLength={140} value={form.name} onChange={event => setForm({ ...form, name: event.target.value })} /></div><div className="field"><label htmlFor="admin-description">Description</label><textarea id="admin-description" required maxLength={1200} value={form.description} onChange={event => setForm({ ...form, description: event.target.value })} /></div><div className="field"><label htmlFor="admin-category">Category</label><select id="admin-category" required value={form.categoryId} onChange={event => setForm({ ...form, categoryId: event.target.value })}>{categories.map(category => <option value={category.id} key={category.id}>{category.name}</option>)}</select></div><div className="field"><label htmlFor="admin-price">Price (cents)</label><input id="admin-price" type="number" min="0" step="1" required value={form.priceCents} onChange={event => setForm({ ...form, priceCents: Number(event.target.value) })} /></div><div className="field"><label htmlFor="admin-stock">Stock quantity</label><input id="admin-stock" type="number" min="0" max="100000" step="1" required value={form.stock} onChange={event => setForm({ ...form, stock: Number(event.target.value) })} /></div><div className="cart-buttons"><button type="button" className="button button-outline" onClick={() => setSelected('')}>New product</button><button className="button" disabled={busy}>{busy ? 'Saving…' : selected ? 'Save changes' : 'Add product'}</button></div></form>
      <section className="admin-list" aria-label="Existing products"><h2>Catalog ({totalCount})</h2>{products.map(product => <button className="admin-product" key={product.id} onClick={() => setSelected(product.id)}><span><strong>{product.name}</strong><br /><small>{product.categoryName}</small></span><span>{product.stock} in stock</span></button>)}<nav className="pagination" aria-label="Admin product pages"><button className="button button-outline" disabled={pageNumber <= 1} onClick={() => setPageNumber(number => number - 1)}>Previous</button><span>Page {pageNumber} of {pageCount}</span><button className="button button-outline" disabled={pageNumber >= pageCount} onClick={() => setPageNumber(number => number + 1)}>Next</button></nav></section></div>
  </div>;
}
