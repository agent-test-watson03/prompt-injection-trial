import { expect, test } from '@playwright/test';

test('shopper browses, gets live suggestions, checks out, and sees the order', async ({ page }) => {
  let recommendationRequests = 0;
  page.on('request', request => {
    if (request.url().includes('/api/store/recommendations')) recommendationRequests += 1;
  });
  await page.goto('/');
  await page.getByRole('heading', { name: /Everyday finds/ }).waitFor();
  await page.getByRole('link', { name: 'Explore the collection' }).click();
  await page.getByRole('link', { name: 'Audio Essential 01' }).first().click();
  await page.getByRole('heading', { name: 'You may also like' }).waitFor();
  await expect.poll(() => recommendationRequests).toBeGreaterThan(0);
  const before = recommendationRequests;
  await page.getByRole('button', { name: 'Add to bag' }).click();
  await expect(page.getByRole('status')).toContainText('Added to your bag.');
  await expect.poll(() => recommendationRequests, { timeout: 2000 }).toBeGreaterThan(before);
  await page.goto('/cart');
  await page.getByRole('link', { name: 'Sign in to checkout' }).click();
  await page.getByLabel('Email address').fill(process.env.SEED_CUSTOMER_EMAIL || '');
  await page.getByLabel('Password').fill(process.env.SEED_CUSTOMER_PASSWORD || '');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('link', { name: 'Continue to checkout' }).waitFor();
  await page.getByRole('link', { name: 'Continue to checkout' }).click();
  await page.getByLabel('Shipping address').fill('500 Sandbox Avenue, Demo City, 10000');
  await page.getByRole('button', { name: 'Place order' }).click();
  await expect(page).toHaveURL(/\/orders\?created=/);
  await expect(page.getByRole('status')).toContainText('Order placed successfully');
  await expect(page.getByRole('heading', { name: 'Orders' })).toBeVisible();
});
